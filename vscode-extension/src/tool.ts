// Pure helpers for calling the matsharp command line. No vscode import, so node's test runner can load them.

/** Arguments of `matsharp run <file>`. The file name is passed as one argument: no shell quoting is involved. */
export function runArgs(file: string): string[] {
    if (!file) throw new Error("A file name is required.");
    return ["run", file];
}

/** Arguments of `matsharp --figures <dir> run <file>`: every figure left open is written to <dir>/figure<N>.png at the end. */
export function figuresArgs(file: string, dir: string): string[] {
    if (!dir) throw new Error("A figures folder is required.");
    return ["--figures", dir, ...runArgs(file)];
}

/** Extracts the version from the output of `matsharp --version` (for example "0.1.1-net11-preview.4"). */
export function parseVersion(output: string): string | undefined {
    const match = /\d+\.\d+\.\d+(?:\.\d+)?(?:-[0-9A-Za-z.-]+)?/.exec(output);
    return match?.[0];
}

/** Picks the figure PNGs from a folder listing and orders them by figure number (figure2 before figure10). */
export function figureFiles(names: readonly string[]): string[] {
    return names
        .map(name => ({ name, n: /^figure(\d+)\.png$/i.exec(name)?.[1] }))
        .filter((x): x is { name: string; n: string } => x.n !== undefined)
        .sort((a, b) => Number(a.n) - Number(b.n))
        .map(x => x.name);
}

/** Removes the indentation common to all non-blank lines and normalises line endings, so a block copied from inside a function still parses. */
export function dedent(text: string): string {
    const lines = text.replace(/\r\n/g, "\n").split("\n");
    const indents = lines.filter(l => l.trim().length > 0).map(l => /^[ \t]*/.exec(l)![0].length);
    const cut = indents.length ? Math.min(...indents) : 0;
    return lines.map(l => l.slice(Math.min(cut, /^[ \t]*/.exec(l)![0].length))).join("\n").replace(/\s+$/, "") + "\n";
}

/** True when the text is empty or only whitespace, so there is nothing to run. */
export function isBlank(text: string): boolean {
    return text.trim().length === 0;
}

/** True for the files the MatSharp commands apply to: .m and .msharp files, or documents whose language is MATLAB, Octave or MatSharp. */
export function isMatlabLike(fileName: string, languageId: string): boolean {
    return /\.(m|msharp)$/i.test(fileName) || ["matsharp", "matlab", "octave"].includes(languageId);
}
