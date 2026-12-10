<div align="center">
  <img src="docs/images/typewriter-icon.png" width="96" alt="Typewriter app icon">

  <h1>Typewriter</h1>

  <p><strong>Just you, your words, and your keyboard.</strong></p>
</div>

I wished for a text editor that was just a text editor: no UI, no noise, just itself. Typewriter is a Windows plain-text editor made to resemble a sheet of paper, leaving you alone with your words and your keyboard. AI helped turn that wish into a working app.

<div align="center">
  <img src="docs/images/typewriter-preview.png" width="760" alt="Typewriter displaying its first-launch quantum mechanics sample page">
</div>

The page is the focus. Controls stay out of the way until you need them; press **F11** to show or hide them. Typewriter saves ordinary text files and offers optional typewriter sounds.

## Build and run

Requires Windows and the .NET 9 SDK. From PowerShell in this directory:

```powershell
dotnet run --project native/Typewriter.csproj -c Release
```

Run the checks with:

```powershell
dotnet run --project native-tests/Typewriter.Tests.csproj -c Release
```

On a new installation, an editable sample page appears on the first launch; later launches open a blank page. An unsaved recovery draft takes priority.

## Credits and license

The project concept and visual direction are by Diego Urena; the software was developed with AI assistance. Source code is available under the MIT license. Bundled fonts, sounds, and sample text have their own notices; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
