using JupyterSharp.Kernels.Abstractions;

namespace MatSharp.JupyterSharp.Kernel;

/// <summary>The entire surface JupyterSharp.Host needs to load this plugin — see IKernelPlugin.</summary>
public sealed class MatSharpKernelPlugin : IKernelPlugin
{
    public string KernelId => "matsharp";

    public IKernel CreateKernel(INotebookHost notebookHost) => new MatSharpKernel();
}
