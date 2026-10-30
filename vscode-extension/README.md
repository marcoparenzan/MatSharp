# MatSharp for VS Code

Write and run MATLAB/Octave code on **MatSharp**, the interpreter written in C# (no MATLAB, no Octave). Part of the
ScienceSharp suite. MIT.

## Requirements

The `matsharp` .NET global tool, version `0.1.1-net11-preview.5` or newer (older builds have no `--version`):

```powershell
dotnet tool install --global MatSharp --add-source D:\Dev\NuGetLocalFeed --prerelease
# or, for the whole suite:  D:\Dev\Science\ScienceSharp\Install-Suite.ps1 -Tools
```

If the command cannot be started, the status bar says "MatSharp not found" and shows this command.

## What it does

| Feature | How |
| --- | --- |
| Run the open file | **MatSharp: Run File**, the play button in the editor title bar, or the status bar item. Runs `matsharp run <file>` as a VS Code task; the output stays in the Terminal panel. |
| Run and see the figures | **MatSharp: Run File and Show Figures** (chart button in the title bar). Runs `matsharp --figures <folder> run <file>` and opens every figure the script left open in a panel beside the editor. |
| Run a selection or the current line | **MatSharp: Run Selection or Line** (also in the editor context menu). The text is written to a temporary script and run with the file's folder as working directory. |
| Interactive session | **MatSharp: Start REPL** opens `matsharp repl` in a terminal. |
| Version check | The status bar shows `MatSharp <version>` when a `.m` file is open. **MatSharp: Show Version** shows it on demand. |
| Language | `.msharp` files are the "MatSharp" language, with MATLAB/Octave syntax highlighting (comments with `%` and `#`, block comments, strings, numbers, keywords, function definitions). `.m` files keep whichever language VS Code or another extension gives them; the MatSharp commands work on `.m` anyway. |

## Settings

| Setting | Default | Meaning |
| --- | --- | --- |
| `matsharp.executablePath` | `matsharp` | The command to run. |
| `matsharp.showStatusBar` | `true` | Show the version item. |

## Limits

- **`.m` files are not claimed as a language.** VS Code ships `.m` as Objective-C, and taking it over would break that. Highlighting for `.m` comes from
  a MATLAB or Octave extension if you have one; this extension adds the run commands.
- **Figures** are shown after the run ends, as images of what `matsharp` wrote. They are not live and not interactive.
- **A selection cannot use functions defined elsewhere in the file**, only what is in the selected text.
- **No debugger, no IntelliSense, no diagnostics.** Errors appear in the output as MatSharp prints them (`Error (line N): ...`); they are not underlined.
- MatSharp covers part of MATLAB/Octave; see the MatSharp README for what works.
- The grammar was written to the TextMate rules but was not rendered in VS Code. Only Windows was tested, and the extension itself is plain JavaScript.
- The extension's command building and text clean-up are unit-tested (8 tests), and the same argument lists were run against the packed `matsharp`
  tool (path with spaces, two figures written). The extension has not been clicked through in VS Code.

## Build

```powershell
cd D:\Dev\Science\MatSharp\vscode-extension
npm install
npm test                       # compiles and runs the unit tests
npx --yes @vscode/vsce package # matsharp-0.1.0.vsix
code --install-extension matsharp-0.1.0.vsix
```
