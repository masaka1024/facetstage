using FacetStage.Viewer;

namespace FacetStage.App;

/// <summary>FacetStage.exe [PMM]. All that it does is in <see cref="WindowProgram"/>.</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args) =>
        WindowProgram.Run(args, text => MessageBox.Show(text, ProgramName.Shown, MessageBoxButtons.OK, MessageBoxIcon.Error));
}
