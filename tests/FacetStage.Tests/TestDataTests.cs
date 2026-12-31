using System.Text;
using FacetStage.Scene;

namespace FacetStage.Tests;

public sealed class TestDataTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void FoundByWalkingUp_AndResolvesPrefixes()
    {
        _folder.Write("testdata.json", Encoding.UTF8.GetBytes("""{ "mmd": "C:\\m", "user": "C:\\u" }"""));
        var deep = Directory.CreateDirectory(Path.Combine(_folder.Path, "a", "b")).FullName;

        var data = TestData.Find(deep);

        Assert.Equal((@"C:\m", null, @"C:\u", null), (data.Mmd, data.Ray, data.User, data.Reference));
        Assert.Equal(@"C:\m\UserFile\Model\ミク.pmd", data.Resolve("mmd:UserFile/Model/ミク.pmd"));
        Assert.Equal(@"C:\u", data.Resolve("user:"));
        Assert.Null(data.Resolve("ray:ray.x"));
        Assert.Equal(@"C:\plain\a.x", data.Resolve(@"C:\plain\a.x"));
    }

    [Fact]
    public void RayFull_IsItsOwnPrefix()
    {
        var data = new TestData { Ray = @"C:\r", RayFull = @"C:\full" };

        Assert.Equal(@"C:\full\ray.x", data.Resolve("rayfull:ray.x"));
        Assert.Equal(@"C:\r\ray.x", data.Resolve("ray:ray.x"));
        Assert.Null(new TestData { Ray = @"C:\r" }.Resolve("rayfull:ray.x"));
    }

    [Fact]
    public void IaAndCheck_HaveTheirOwnKeys()
    {
        var data = TestData.Load(_folder.Write("testdata.json", Encoding.UTF8.GetBytes("""{ "ia": "C:\\i", "check": "C:\\確認用" }""")));

        Assert.Equal(@"C:\i\IA.pmx", data.Resolve("ia:IA.pmx"));
        Assert.Equal(@"C:\確認用\a.pmx", data.Resolve("check:a.pmx"));
        Assert.Null(new TestData().Resolve("ia:IA.pmx"));
    }

    [Fact]
    public void Alicia_IsTheFolderOfTheModelAndItsMotions()
    {
        var data = TestData.Load(_folder.Write("testdata.json", Encoding.UTF8.GetBytes("""{ "alicia": "C:\\a" }""")));

        Assert.Equal(@"C:\a\MMD\Alicia_solid.pmx", data.Resolve("alicia:MMD/Alicia_solid.pmx"));
        Assert.Null(new TestData().Resolve("alicia:MMD"));
    }

    [Fact]
    public void V4x_IsAFolderOfItsOwn()
    {
        var data = TestData.Load(_folder.Write("testdata.json", Encoding.UTF8.GetBytes("""{ "v4x": "C:\\v" }""")));

        Assert.Equal(@"C:\v\a.pmx", data.Resolve("v4x:a.pmx"));
        Assert.Null(new TestData().Resolve("v4x:a.pmx"));
    }

    [Fact]
    public void Motion_IsTheFolderOfTheRecordedMotions()
    {
        var data = TestData.Load(_folder.Write("testdata.json", Encoding.UTF8.GetBytes("""{ "motion": "C:\\動き" }""")));

        Assert.Equal(@"C:\動き\camera\run", data.Resolve("motion:camera/run"));
        Assert.Null(new TestData().Resolve("motion:camera"));
    }

    [Fact]
    public void Edit_IsTheFolderOfTheRecordedEditing()
    {
        var data = TestData.Load(_folder.Write("testdata.json", Encoding.UTF8.GetBytes("""{ "edit": "C:\\編集" }""")));

        Assert.Equal(@"C:\編集\delete\after.pmm", data.Resolve("edit:delete/after.pmm"));
        Assert.Null(new TestData().Resolve("edit:delete"));
    }

    [Fact]
    public void Output_IsTheFolderOfTheRecordedFilmsAndEffects()
    {
        var data = TestData.Load(_folder.Write("testdata.json", Encoding.UTF8.GetBytes("""{ "output": "C:\\出力" }""")));

        Assert.Equal(@"C:\出力\film\film_30.avi", data.Resolve("output:film/film_30.avi"));
        Assert.Null(new TestData().Resolve("output:film"));
    }

    [Fact]
    public void Rest_IsTheFolderOfTheOtherRecordings()
    {
        var data = TestData.Load(_folder.Write("testdata.json", Encoding.UTF8.GetBytes("""{ "rest": "C:\\残り" }""")));

        Assert.Equal(@"C:\残り\lips\vowels.vmd", data.Resolve("rest:lips/vowels.vmd"));
        Assert.Null(new TestData().Resolve("rest:lips"));
    }

    [Fact]
    public void WithoutAFile_EverythingIsMissing()
    {
        var data = TestData.Find(_folder.Path);

        Assert.Null(data.Resolve("mmd:x"));
    }

    [Fact]
    public void BrokenFile_IsAFormatException()
    {
        var path = _folder.Write("testdata.json", "{ nope"u8.ToArray());

        Assert.Throws<FormatException>(() => TestData.Load(path));
    }
}
