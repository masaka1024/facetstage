using System.Text;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Render;
using FacetStage.Viewer;

namespace FacetStage.MenuCheck;

/// <summary>Writes the table of all menu items, see <see cref="MenuTable"/>. The window is made but never shown.</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args is not [var file])
        {
            Console.WriteLine("使い方: FacetStage.MenuCheck <書き出す.md>（今ある表は置き換える）");
            return 2;
        }

        // Not the settings of the user.
        var settings = Path.Combine(Path.GetTempPath(), $"FacetStage-menu-{Guid.NewGuid():N}");
        try
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Speech.Current = Language.Japanese;
            using var gpu = Gpu.Create(debug: false);
            using var form = new MainForm(gpu, new PlayerSettings(Path.Combine(settings, "settings.json")), takesFocus: false);
            var entries = MenuTable.Of(form);
            File.WriteAllText(file, MenuTable.Write(entries), new UTF8Encoding(false));
            Console.WriteLine($"書き出しました: {file}（{entries.Length}項目、作らない {entries.Count(entry => !entry.Works)}）");
            return 0;
        }
        finally
        {
            if (Directory.Exists(settings))
            {
                Directory.Delete(settings, recursive: true);
            }
        }
    }
}
