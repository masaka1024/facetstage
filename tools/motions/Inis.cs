using System.Text;

namespace FacetStage.Motions;

/// <summary>One whole record.ini for each recording, so that it only has to be copied to where MMD is.</summary>
internal static class Inis
{
    public const string Folder = "ini";

    public static void Write(Folders folders, IEnumerable<TestProject> projects)
    {
        var folder = Directory.CreateDirectory(Path.Combine(folders.Out, Folder)).FullName;
        foreach (var project in projects)
        {
            One(project.Name, project.Images);
        }

        // The same projects once more: with 60 pictures per second, and standing still.
        One("move_basic_60");
        One("camera_60");
        One("effects_misc_stopped", 150);
        foreach (var name in new[] { "sample1", "sample2", "sample3" })
        {
            One(name, 0, 100, 300, 500, 700);
            One(name + "_physics", 0, 100, 300, 500, 700);
        }

        // A second recording does not overwrite the first: the recorder adds _2 to the name.
        void One(string name, params int[] images) => File.WriteAllText(
            Path.Combine(folder, name + ".ini"),
            $"arm=1\r\nmode=motion\r\nimages={string.Join(",", images)}\r\nout={Path.Combine(folders.Recordings, name, "run")}\r\n",
            new UTF8Encoding(false));
    }
}
