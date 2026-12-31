using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FacetStage.Tests;

/// <summary>The folder that tools\package.ps1 makes, made once for all these tests. Its name has a space and Japanese letters.</summary>
public sealed class PackageFixture : IDisposable
{
    private readonly TempFolder _folder = new("配る 形");
    private string? _problem;
    private bool _isMade;

    /// <summary>What the tool gets as -Out.</summary>
    public string Out => Path.Combine(_folder.Path, "日本 語");

    public string Folder
    {
        get
        {
            if (!_isMade)
            {
                _isMade = true;
                var (code, text) = Run(Out);
                _problem = code == 0 ? null : text;
            }

            // As on a PC that has never made one. The tests must not get them from the network either.
            Assert.SkipWhen(_problem is not null && Regex.IsMatch(_problem, "NU110[0-9]"), "The parts of .NET for the folder are not on this PC.");
            Assert.True(_problem is null, _problem);
            return Path.Combine(Out, "FacetStage");
        }
    }

    internal static (int Code, string Text) Run(string place)
    {
        var start = new ProcessStartInfo("powershell.exe", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.GetFullPath(Path.Combine(TestPaths.Scenes, "..", "tools", "package.ps1")), "-Out", place])
        {
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, CreateNoWindow = true,
        };

        // What the test runner says to its own .NET is not for another one.
        foreach (var name in start.Environment.Keys.Where(name => name.StartsWith("DOTNET_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            start.Environment.Remove(name);
        }

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var text = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(3)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("The folder was not made in time.");
        }

        return (process.ExitCode, text.Result + error.Result);
    }

    public void Dispose() => _folder.Dispose();
}

/// <summary>The folder for people without .NET: nothing in it is of others but what may be, and it runs with what it has.</summary>
[Collection(nameof(VideoCodecTests))]
public sealed partial class PackageTests(PackageFixture package) : IClassFixture<PackageFixture>, IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(100);

    private static readonly string Repository = Path.GetFullPath(Path.Combine(TestPaths.Scenes, ".."));

    private static readonly string Packages = Environment.GetEnvironmentVariable("NUGET_PACKAGES") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>Every file is one of a named package, byte for byte, or has a name of ours; and in none stands a name of this PC, or of what must not be in it.</summary>
    [Fact]
    public void Package_HasNothingOfOthers()
    {
        var folder = package.Folder;
        var known = Parts(folder).SelectMany(part => Directory.EnumerateFiles(part.Folder, "*", SearchOption.AllDirectories)).Where(file => Path.GetExtension(file) is ".dll" or ".exe").ToLookup(Path.GetFileName, StringComparer.OrdinalIgnoreCase);
        var wrong = new List<string>();
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(folder, file);
            var bytes = File.ReadAllBytes(file);
            var isOurs = Ours().IsMatch(name);
            if (!isOurs && !known[Path.GetFileName(file)].Any(other => bytes.AsSpan().SequenceEqual(File.ReadAllBytes(other))))
            {
                wrong.Add($"{name}: of no package that is named");
            }

            // The guide and the notices may speak of others.
            wrong.AddRange(Names(isOurs && Path.GetExtension(file) == ".dll").Where(text => text != "ray-mmd" || Path.GetExtension(file) != ".md").Where(text => Stands(bytes, text)).Select(text => $"{name}: {text}"));
        }

        Assert.Equal("", string.Join(Environment.NewLine, wrong));
    }

    /// <summary>The search itself: large and small letters are the same, and so is a path in a JSON file, with each \ twice.</summary>
    [Theory]
    [InlineData(@"x C:\USERS\me", @":\Users\")]
    [InlineData(@"{""a"":""C:\\Users\\me""}", @":\Users\")]
    [InlineData(@"d:\work\名前\b", @"D:\Work\名前")]
    [InlineData(@"d:\\work\\名前\\b", @"D:\Work\名前")]
    public void Search_FindsOtherSpellings(string contents, string text)
    {
        Assert.All(new[] { Encoding.UTF8, Encoding.Unicode, CodePagesEncodingProvider.Instance.GetEncoding(932)! }, encoding => Assert.True(Stands(encoding.GetBytes(contents), text)));
        Assert.False(Stands(Encoding.UTF8.GetBytes(contents), text + "x"));
    }

    /// <summary>The same by what is in them: no file is one of MMD, ray-mmd or the models of the tests, whatever its name.</summary>
    [Theory]
    [InlineData("mmd:")]
    [InlineData("ray:")]
    [InlineData("rayfull:")]
    [InlineData("alicia:")]
    [InlineData("v4x:")]
    [InlineData("ia:")]
    [InlineData("check:")]
    public void Package_HasNoFileOf(string others)
    {
        var place = TestPaths.Require(others);
        var ours = Directory.EnumerateFiles(package.Folder, "*", SearchOption.AllDirectories).Where(file => new FileInfo(file).Length > 0).ToLookup(file => new FileInfo(file).Length);
        Assert.NotEmpty(ours);
        var same = new DirectoryInfo(place).EnumerateFiles("*", SearchOption.AllDirectories).Where(file => ours.Contains(file.Length))
            .SelectMany(file => ours[file.Length].Where(own => Hash(own) == Hash(file.FullName)).Select(own => $"{Path.GetFileName(own)} = {file.Name}"));
        Assert.Equal("", string.Join(Environment.NewLine, same));

        static string Hash(string file)
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
    }

    /// <summary>Each part that is in the folder is named with its version in THIRD-PARTY-NOTICES.md, and the terms are there in full.</summary>
    [Fact]
    public void Package_HasAllTerms()
    {
        var folder = package.Folder;
        var notices = File.ReadAllText(Path.Combine(folder, "THIRD-PARTY-NOTICES.md"));
        Assert.Equal(File.ReadAllText(Path.Combine(Repository, "THIRD-PARTY-NOTICES.md")), notices);
        var used = notices[..notices.IndexOf("## テストだけが使うもの", StringComparison.Ordinal)];
        Assert.All(Parts(folder), part => Assert.Contains($"{part.Name} {part.Version}", used, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("Permission is hereby granted, free of charge", used);
        Assert.Contains("THE SOFTWARE IS PROVIDED \"AS IS\"", used);
        Assert.All(["dotnet-LICENSE.txt", "dotnet-THIRD-PARTY-NOTICES.txt", "dotnet-windowsdesktop-LICENSE.txt", "dotnet-library-LICENSE.txt", "physics-LICENSE.txt"], name =>
        {
            Assert.Contains(name, used);
            Assert.True(new FileInfo(Path.Combine(folder, "licenses", name)).Length > 500, name);
        });
        Assert.All(["使い方.md", "LICENSE"], name => Assert.Equal(File.ReadAllBytes(Path.Combine(Repository, name)), File.ReadAllBytes(Path.Combine(folder, name))));
    }

    /// <summary>What somebody else has put there stays, and the tool says so.</summary>
    [Fact]
    public void Tool_LeavesWhatItHasNotMade()
    {
        var file = _folder.Write(@"FacetStage\私の物.txt", "x"u8.ToArray());
        var (code, text) = PackageFixture.Run(_folder.Path);
        Assert.Equal(1, code);
        Assert.Contains("触りません", text);
        Assert.Equal([file], Directory.GetFiles(_folder.Path, "*", SearchOption.AllDirectories));

        // Its own folder, with a file more and then with one that was changed.
        var folder = package.Folder;
        var more = Path.Combine(folder, "動画.mp4");
        File.WriteAllText(more, "x");
        Refuses("動画.mp4");
        File.Delete(more);
        var guide = Path.Combine(folder, "使い方.md");
        var before = File.ReadAllBytes(guide);
        File.AppendAllText(guide, "x");
        Refuses("使い方.md");
        File.WriteAllBytes(guide, before);

        void Refuses(string name)
        {
            var (code, text) = PackageFixture.Run(package.Out);
            Assert.Equal(1, code);
            Assert.Contains(name, text);
            Assert.Equal([folder], Directory.GetFileSystemEntries(package.Out));
        }
    }

    [Fact]
    public void Tool_MakesItsOwnFolderAnew()
    {
        var program = Path.Combine(package.Folder, "FacetStage.exe");
        var before = File.GetCreationTimeUtc(program);
        var (code, text) = PackageFixture.Run(package.Out);
        Assert.True(code == 0, text);
        Assert.True(File.GetCreationTimeUtc(program) > before);
        Assert.Equal([package.Folder], Directory.GetFileSystemEntries(package.Out));
    }

    /// <summary>A sample of MMD becomes a film with nothing but this folder and Windows, also from a folder with a plain name.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Export_RunsWithoutDotNet(bool hasJapaneseName)
    {
        var project = TestPaths.Require("mmd:UserFile/サンプル（きしめん).pmm");
        var folder = hasJapaneseName ? package.Folder : CopyOf(package.Folder);
        var film = Path.Combine(_folder.Path, hasJapaneseName ? "出 力.mp4" : "film.mp4");
        var start = new ProcessStartInfo(Path.Combine(folder, "FacetStage.Viewer.exe"), ["export", project, "--out", film, "--last", "60", "--mmd", TestPaths.Require("mmd:")])
        {
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
        };
        start.Environment.Clear();
        foreach (var (name, value) in WithoutDotNet())
        {
            start.Environment[name] = value;
        }

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        var text = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var modules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var watch = Stopwatch.StartNew();
        while (!process.HasExited && watch.Elapsed < Patience)
        {
            modules.UnionWith(ModulesOf(process));
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("The film was not written in time.");
        }

        Assert.True(process.ExitCode == 0, await text + await error);
        var bytes = File.ReadAllBytes(film);
        Assert.True(bytes.Length > 10_000);
        Assert.Equal("ftyp", Encoding.ASCII.GetString(bytes, 4, 4));
        AreOfTheFolder(modules, folder, "Vortice.Direct3D12.dll");
        Assert.True(Directory.Exists(Path.Combine(Home, "AppData", "Local", "FacetStage")), "It has written somewhere else than in the folder that it was given for its files.");
    }

    /// <summary>The program for people, on a desktop that is never shown, and the helper that it starts for an effect.</summary>
    [Fact]
    public void Window_AndItsHelper_RunWithoutDotNet()
    {
        var folder = package.Folder;
        var effect = ShaderHostTests.Endless.Replace("technique T", "technique T < string MMDPass = \"object_ss\"; >");
        var project = ProjectPlayTests.Write(_folder, "a", effect, hasSound: false);
        _folder.Write(@"MMD\MikuMikuDance.exe", []);
        _folder.Write(@"MMD\Data\a.txt", []);

        // The program gets the variables of the tests besides, so what speaks of .NET is emptied.
        var variables = Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(name => name.StartsWith("DOTNET", StringComparison.OrdinalIgnoreCase)).Append(StartupHook.Variable).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(name => name, _ => "", StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in WithoutDotNet())
        {
            variables[name] = value;
        }

        var (window, helper) = ViewerProgram.WatchUnseen(
            Path.Combine(folder, "FacetStage.exe"), [project, "--settings", Path.Combine(_folder.Path, "settings.json"), "--mmd", Path.Combine(_folder.Path, "MMD")], variables, process =>
            {
                HashSet<string> window = new(StringComparer.OrdinalIgnoreCase), helper = new(StringComparer.OrdinalIgnoreCase);
                Assert.True(SpinWait.SpinUntil(() =>
                {
                    Thread.Sleep(10);
                    window.UnionWith(ModulesOf(process));
                    foreach (var id in ChildProcesses.Of("FacetStage.FxHost.exe", process.Id))
                    {
                        try
                        {
                            using var host = Process.GetProcessById(id);
                            helper.UnionWith(ModulesOf(host));
                        }
                        catch (ArgumentException)
                        {
                            // It has just ended.
                        }
                    }

                    return process.HasExited || helper.Any(file => Path.GetFileName(file).StartsWith("d3dcompiler", StringComparison.OrdinalIgnoreCase));
                }, Patience), string.Join(Environment.NewLine, helper));
                Assert.False(process.HasExited);
                return (window, helper);
            });
        AreOfTheFolder(window, folder, "System.Windows.Forms.dll");
        AreOfTheFolder(helper, folder, "FacetStage.FxHost.dll");
    }

    private string Home => Path.Combine(_folder.Path, "家 home");

    /// <summary>What a program needs of Windows, a home of its own, and a folder without anything where .NET would be.</summary>
    private Dictionary<string, string> WithoutDotNet()
    {
        var nothing = Directory.CreateDirectory(Path.Combine(_folder.Path, "nothing")).FullName;
        var local = Directory.CreateDirectory(Path.Combine(Home, "AppData", "Local")).FullName;
        var roaming = Directory.CreateDirectory(Path.Combine(Home, "AppData", "Roaming")).FullName;
        Dictionary<string, string> variables = new(StringComparer.OrdinalIgnoreCase)
        {
            ["PATH"] = Environment.SystemDirectory, ["USERPROFILE"] = Home, ["LOCALAPPDATA"] = local, ["APPDATA"] = roaming, ["DOTNET_ROOT"] = nothing, ["DOTNET_ROOT_X64"] = nothing, ["DOTNET_MULTILEVEL_LOOKUP"] = "0",
        };
        foreach (var name in new[] { "SystemRoot", "SystemDrive", "windir", "ComSpec", "TEMP", "TMP", "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE", "OS", "ProgramData" })
        {
            if (Environment.GetEnvironmentVariable(name) is { } value)
            {
                variables[name] = value;
            }
        }

        return variables;
    }

    /// <summary>.NET and all else that the folder has came from there; nothing came from an installed .NET.</summary>
    private static void AreOfTheFolder(HashSet<string> modules, string folder, string expected)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var own = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.All(["coreclr.dll", "hostfxr.dll", "hostpolicy.dll", "System.Private.CoreLib.dll", expected], name => Assert.Contains(Path.Combine(folder, name), modules, StringComparer.OrdinalIgnoreCase));
        Assert.DoesNotContain(modules, file => file.Contains(@"\dotnet\", StringComparison.OrdinalIgnoreCase) || file.Contains(@"\.nuget\", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(modules, file => own.Contains(Path.GetFileName(file)) && !file.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && !file.StartsWith(windows, StringComparison.OrdinalIgnoreCase));
    }

    private static string[] ModulesOf(Process process)
    {
        try
        {
            process.Refresh();
            return [.. process.Modules.Cast<ProcessModule>().Select(module => module.FileName)];
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // It has only begun, or has just ended.
            return [];
        }
    }

    private string CopyOf(string folder)
    {
        var copy = Path.Combine(_folder.Path, "plain");
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var place = Path.Combine(copy, Path.GetRelativePath(folder, file));
            Directory.CreateDirectory(Path.GetDirectoryName(place)!);
            File.Copy(file, place);
        }

        return copy;
    }

    /// <summary>The packages whose files are in the folder, from what the programs themselves say.</summary>
    private static (string Name, string Version, string Folder)[] Parts(string folder)
    {
        var parts = Directory.GetFiles(folder, "*.deps.json").SelectMany(file =>
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(file));
            return document.RootElement.GetProperty("libraries").EnumerateObject().Select(library => library.Name.Split('/')).Where(library => !library[0].StartsWith("FacetStage", StringComparison.Ordinal)).ToArray();
        }).Select(library => (Name: library[0].Replace("runtimepack.", ""), Version: library[1])).Distinct().Select(library => (library.Name, library.Version, Path.Combine(Packages, library.Name.ToLowerInvariant(), library.Version))).ToArray();
        Assert.True(parts.Length > 8, $"{parts.Length}");
        return parts;
    }

    /// <param name="isOurLibrary">Microsoft's own files name the places where Microsoft has made them; ours must not.</param>
    private static IEnumerable<string> Names(bool isOurLibrary)
    {
        string[] names = [":\\Users\\", ":/Users/", Repository, "ray-mmd", "MMEffect.dll", "MMHack", "新MMD", .. isOurLibrary ? [".pdb"] : Array.Empty<string>()];
        // The folder of the repository is usually called as the program itself, which may be named.
        var place = Path.GetFileName(Repository);
        return names.Concat(new[] { place, Environment.UserName }.Where(name => name.Length >= 4 && !name.Equals("FacetStage", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>In any of the ways in which Windows and MMD write letters, large or small, and with each \ once or, as in JSON, twice.</summary>
    private static bool Stands(byte[] bytes, string text)
    {
        var small = Small(bytes);
        return new[] { Encoding.UTF8, Encoding.Unicode, CodePagesEncodingProvider.Instance.GetEncoding(932)! }
            .Any(encoding => new[] { text, text.Replace(@"\", @"\\") }.Any(way => small.AsSpan().IndexOf(Small(encoding.GetBytes(way))) >= 0));

        // The second byte of a Japanese letter can look like a large letter. It becomes the same on both sides, so nothing is missed.
        static byte[] Small(byte[] bytes) => Array.ConvertAll(bytes, value => value is >= (byte)'A' and <= (byte)'Z' ? (byte)(value | 0x20) : value);
    }

    [GeneratedRegex(@"^(FacetStage(\.(Compare|Edit|Film|Formats|Fx|FxHost|Physics|Render|Scene|Viewer))?\.dll|FacetStage(\.(FxHost|Viewer))?\.(exe|deps\.json|runtimeconfig\.json)|Assets\\(standard\.fx|(deform|overlay)\.hlsl|toon(0[1-9]|10)\.png)|使い方\.md|LICENSE|THIRD-PARTY-NOTICES\.md|中身\.txt|licenses\\(dotnet-(LICENSE|THIRD-PARTY-NOTICES|windowsdesktop-LICENSE|library-LICENSE)|physics-LICENSE)\.txt)$")]
    private static partial Regex Ours();
}
