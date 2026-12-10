using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Typewriter;

public sealed record TextDocument
{
    public const int Limit = 5 * 1024 * 1024;
    public string Name { get; init; } = "Untitled.txt";
    public string? PageHeader { get; init; } = "";
    public bool DisplayPageNumber { get; init; } = true;
    public string? Path { get; init; }
    public string Text { get; init; } = "";
    public string SavedText { get; init; } = "";
    public string EncodingName { get; init; } = "utf-8";
    public bool Bom { get; init; }
    public string? Fingerprint { get; init; }
    public bool IsDirty => Text != SavedText;

    public static TextDocument Decode(byte[] bytes, string? path = null)
    {
        if (bytes.Length > Limit) throw new IOException("This first version supports files up to 5 MB.");
        string name = "utf-8"; int offset = 0; bool bom = false;
        if (bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) { offset = 3; bom = true; }
        else if (bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xfe })) { name = "utf-16le"; offset = 2; bom = true; }
        else if (bytes.AsSpan().StartsWith(new byte[] { 0xfe, 0xff })) { name = "utf-16be"; offset = 2; bom = true; }
        string text;
        try { text = GetEncoding(name, false).GetString(bytes, offset, bytes.Length - offset); }
        catch (DecoderFallbackException) { throw new IOException("This file is not valid UTF-8 or UTF-16 text. It has not been changed."); }
        if (text.Contains('\0')) throw new IOException("This appears to be a binary file. It has not been changed.");
        return new TextDocument { Name = path is null ? "Untitled.txt" : System.IO.Path.GetFileName(path), PageHeader = path is null ? "" : null,
            Path = path, Text = text, SavedText = text, EncodingName = name, Bom = bom, Fingerprint = Hash(bytes) };
    }

    public byte[] Encode()
    {
        var encoding = GetEncoding(EncodingName, Bom);
        var body = encoding.GetBytes(Text); var prefix = encoding.GetPreamble();
        if (body.Length + prefix.Length > Limit) throw new IOException("The encoded file exceeds this version’s 5 MB limit.");
        return [.. prefix, .. body];
    }

    static Encoding GetEncoding(string name, bool bom) => name switch
    {
        "utf-8" => new UTF8Encoding(bom, true),
        "utf-16le" => new UnicodeEncoding(false, bom, true),
        "utf-16be" => new UnicodeEncoding(true, bom, true),
        _ => throw new IOException("Unsupported text encoding.")
    };

    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    public static async Task<TextDocument> Open(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > Limit) throw new IOException("This first version supports files up to 5 MB.");
        // Follow an existing symbolic link rather than replacing the link itself.
        var resolved = info.ResolveLinkTarget(true)?.FullName ?? info.FullName;
        return Decode(await File.ReadAllBytesAsync(resolved).ConfigureAwait(false), resolved);
    }

    public async Task<TextDocument> Save(string destination, bool overwrite = false)
    {
        destination = System.IO.Path.GetFullPath(destination);
        if (File.Exists(destination)) destination = new FileInfo(destination).ResolveLinkTarget(true)?.FullName ?? destination;
        if (!overwrite && string.Equals(destination, Path, StringComparison.OrdinalIgnoreCase))
        {
            var disk = File.Exists(destination) ? Hash(await File.ReadAllBytesAsync(destination).ConfigureAwait(false)) : null;
            if (disk != Fingerprint) throw new FileConflictException();
        }
        var bytes = Encode();
        await AtomicWrite(destination, bytes).ConfigureAwait(false);
        return this with { Path = destination, Name = System.IO.Path.GetFileName(destination), SavedText = Text, Fingerprint = Hash(bytes) };
    }

    public static async Task AtomicWrite(string path, byte[] bytes)
    {
        string temporary = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, $".{System.IO.Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
            {
                await stream.WriteAsync(bytes).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

public sealed class FileConflictException() : IOException("The file has changed outside Typewriter.");

public sealed class RecoveryStore(string directory)
{
    public string FileName { get; } = System.IO.Path.Combine(directory, "recovery.json");
    readonly SemaphoreSlim gate = new(1, 1);

    public TextDocument? Read()
    {
        if (!File.Exists(FileName)) return null;
        if (new FileInfo(FileName).Length > TextDocument.Limit * 6) throw new IOException("The recovery file is too large.");
        var doc = JsonSerializer.Deserialize<TextDocument>(File.ReadAllText(FileName));
        if (doc is null || doc.Text is null || doc.SavedText is null || doc.Name is null ||
            doc.Text.Length > TextDocument.Limit || doc.SavedText.Length > TextDocument.Limit ||
            !new[] { "utf-8", "utf-16le", "utf-16be" }.Contains(doc.EncodingName))
            throw new IOException("The recovery file could not be read. It has been left untouched.");
        return doc;
    }

    public async Task Write(TextDocument doc)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!doc.IsDirty) { if (File.Exists(FileName)) File.Delete(FileName); return; }
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FileName)!);
            await TextDocument.AtomicWrite(FileName, JsonSerializer.SerializeToUtf8Bytes(doc)).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }
}
