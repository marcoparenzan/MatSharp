import * as cp from "child_process";
import * as fs from "fs";
import * as os from "os";
import * as path from "path";
import * as vscode from "vscode";
import { dedent, figureFiles, figuresArgs, isBlank, isMatlabLike, parseVersion, runArgs } from "./tool";

let statusBar: vscode.StatusBarItem;
let output: vscode.OutputChannel;
let tempDir: string | undefined;

function config() { return vscode.workspace.getConfiguration("matsharp"); }
function exe(): string { return config().get<string>("executablePath", "matsharp") || "matsharp"; }

const INSTALL_HELP = "Install it with: dotnet tool install --global MatSharp --add-source D:\\Dev\\NuGetLocalFeed --prerelease";

/** Runs `matsharp --version`; undefined when the command cannot be started or is too old to know --version. */
function readVersion(): Promise<string | undefined> {
    return new Promise(resolve => {
        cp.execFile(exe(), ["--version"], { timeout: 15000, windowsHide: true }, (error, stdout) =>
            resolve(error ? undefined : parseVersion(stdout)));
    });
}

async function refreshStatusBar(): Promise<void> {
    const editor = vscode.window.activeTextEditor;
    const relevant = editor && isMatlabLike(editor.document.fileName, editor.document.languageId);
    if (!config().get<boolean>("showStatusBar", true) || !relevant) { statusBar.hide(); return; }
    const version = await readVersion();
    if (version) {
        statusBar.text = `$(play) MatSharp ${version}`;
        statusBar.tooltip = "MatSharp: click to run the current file";
        statusBar.command = "matsharp.runFile";
    } else {
        statusBar.text = "$(warning) MatSharp not found";
        statusBar.tooltip = `The command '${exe()}' could not be started, or it does not support --version. ${INSTALL_HELP}`;
        statusBar.command = "matsharp.showVersion";
    }
    statusBar.show();
}

/** Runs matsharp as a VS Code task. ProcessExecution passes each argument as is, so paths with spaces need no quoting. */
async function runTask(label: string, args: string[], cwd: string | undefined): Promise<void> {
    const task = new vscode.Task(
        { type: "matsharp" }, vscode.TaskScope.Workspace, label, "MatSharp",
        new vscode.ProcessExecution(exe(), args, { cwd }));
    task.presentationOptions = { reveal: vscode.TaskRevealKind.Always, panel: vscode.TaskPanelKind.Shared, clear: true, focus: false };
    await vscode.tasks.executeTask(task);
}

function activeCwd(editor: vscode.TextEditor): string | undefined {
    const doc = editor.document;
    if (doc.uri.scheme === "file") return path.dirname(doc.uri.fsPath);
    return vscode.workspace.workspaceFolders?.[0]?.uri.fsPath;
}

/** Saves the editor's file when it has unsaved changes. Returns the file path, or undefined if there is nothing to run. */
async function savedFile(editor: vscode.TextEditor): Promise<string | undefined> {
    const doc = editor.document;
    if (doc.uri.scheme !== "file") { void vscode.window.showWarningMessage("MatSharp: save the file to disk first."); return undefined; }
    if (doc.isDirty && !(await doc.save())) return undefined;
    return doc.fileName;
}

async function runFile(): Promise<void> {
    const editor = vscode.window.activeTextEditor;
    if (!editor) { void vscode.window.showWarningMessage("MatSharp: open a .m file first."); return; }
    const file = await savedFile(editor);
    if (file) await runTask(`run ${path.basename(file)}`, runArgs(file), activeCwd(editor));
}

async function runSelection(): Promise<void> {
    const editor = vscode.window.activeTextEditor;
    if (!editor) { void vscode.window.showWarningMessage("MatSharp: open a .m file first."); return; }
    const selection = editor.selection;
    const text = selection.isEmpty ? editor.document.lineAt(selection.active.line).text : editor.document.getText(selection);
    if (isBlank(text)) { void vscode.window.showInformationMessage("MatSharp: nothing to run."); return; }
    tempDir ??= fs.mkdtempSync(path.join(os.tmpdir(), "matsharp-"));
    const file = path.join(tempDir, "snippet.m");
    fs.writeFileSync(file, dedent(text), "utf8");
    await runTask(selection.isEmpty ? `run line ${selection.active.line + 1}` : "run selection", runArgs(file), activeCwd(editor));
}

/** Runs the file with --figures into a fresh folder, then shows every figure it wrote in a panel beside the editor. */
async function runFileWithFigures(): Promise<void> {
    const editor = vscode.window.activeTextEditor;
    if (!editor) { void vscode.window.showWarningMessage("MatSharp: open a .m file first."); return; }
    const file = await savedFile(editor);
    if (!file) return;
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), "matsharp-figs-"));
    output.clear();
    output.show(true);
    output.appendLine(`> ${exe()} ${figuresArgs(file, dir).join(" ")}`);
    const code = await new Promise<number | null>(resolve => {
        const child = cp.spawn(exe(), figuresArgs(file, dir), { cwd: activeCwd(editor), windowsHide: true });
        child.stdout.on("data", d => output.append(String(d)));
        child.stderr.on("data", d => output.append(String(d)));
        child.on("error", err => { output.appendLine(`Could not start '${exe()}': ${err.message}. ${INSTALL_HELP}`); resolve(null); });
        child.on("close", resolve);
    });
    if (code !== 0) { void vscode.window.showErrorMessage(`MatSharp: the run ended with ${code === null ? "an error" : "exit code " + code}. See the MatSharp output.`); }
    const pngs = figureFiles(fs.readdirSync(dir));
    if (pngs.length === 0) {
        if (code === 0) void vscode.window.showInformationMessage("MatSharp: the script ran and left no figure open.");
        return;
    }
    showFigures(path.basename(file), dir, pngs);
}

function showFigures(title: string, dir: string, names: string[]): void {
    const panel = vscode.window.createWebviewPanel("matsharpFigures", `Figures: ${title}`, vscode.ViewColumn.Beside, { enableScripts: false });
    const images = names.map(name => {
        const data = fs.readFileSync(path.join(dir, name)).toString("base64");
        return `<figure><img alt="${name}" src="data:image/png;base64,${data}"><figcaption>${name}</figcaption></figure>`;
    }).join("\n");
    panel.webview.html = `<!doctype html><html><head><meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline';">
<style>body{font-family:var(--vscode-font-family);color:var(--vscode-foreground);padding:8px}
figure{margin:0 0 16px}img{max-width:100%;background:#fff;border:1px solid var(--vscode-panel-border)}
figcaption{font-size:12px;opacity:.7;margin-top:4px}</style></head><body>${images}</body></html>`;
    panel.onDidDispose(() => { try { fs.rmSync(dir, { recursive: true, force: true }); } catch { /* best effort */ } });
}

function startRepl(): void {
    const editor = vscode.window.activeTextEditor;
    const terminal = vscode.window.createTerminal({
        name: "MatSharp REPL",
        shellPath: exe(),
        shellArgs: ["repl"],
        cwd: editor ? activeCwd(editor) : vscode.workspace.workspaceFolders?.[0]?.uri.fsPath,
    });
    terminal.show();
}

async function showVersion(): Promise<void> {
    const version = await readVersion();
    if (version) void vscode.window.showInformationMessage(`MatSharp ${version} (${exe()})`);
    else void vscode.window.showErrorMessage(`MatSharp: the command '${exe()}' could not be started, or it is too old to report a version. ${INSTALL_HELP}`);
}

export function activate(context: vscode.ExtensionContext): void {
    statusBar = vscode.window.createStatusBarItem(vscode.StatusBarAlignment.Right, 90);
    output = vscode.window.createOutputChannel("MatSharp");
    context.subscriptions.push(
        statusBar,
        output,
        vscode.commands.registerCommand("matsharp.runFile", runFile),
        vscode.commands.registerCommand("matsharp.runFileWithFigures", runFileWithFigures),
        vscode.commands.registerCommand("matsharp.runSelection", runSelection),
        vscode.commands.registerCommand("matsharp.startRepl", startRepl),
        vscode.commands.registerCommand("matsharp.showVersion", showVersion),
        vscode.window.onDidChangeActiveTextEditor(() => void refreshStatusBar()),
        vscode.workspace.onDidChangeConfiguration(e => { if (e.affectsConfiguration("matsharp")) void refreshStatusBar(); }),
    );
    void refreshStatusBar();
}

export function deactivate(): void {
    if (tempDir) { try { fs.rmSync(tempDir, { recursive: true, force: true }); } catch { /* best effort */ } }
}
