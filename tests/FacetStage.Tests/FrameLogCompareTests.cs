using FacetStage.Compare;

namespace FacetStage.Tests;

public class FrameLogCompareTests
{
    private static string Log(params string[] events) => $$"""{"version":1,"events":[{{string.Join(",\n", events)}}],"dumps":[]}""";

    private static string Draw(string fields) => $$"""{"event":0,"kind":"Draw","draw":0,{{fields}}}""";

    private static FrameLogDifference Different(string reference, string actual)
    {
        var difference = FrameLogCompare.Compare(reference, actual);
        Assert.NotNull(difference);
        return difference;
    }

    [Fact]
    public void SameLog_IsEqual()
    {
        var log = Log(
            """{"event":0,"kind":"Clear","flags":3,"z":1.0}""",
            Draw("""
                "object":1,"technic":null,"states":{"CULLMODE":1},"textures":[{"id":4,"format":21},null],"world":[1.0,"NaN"]
                """));

        Assert.Null(FrameLogCompare.Compare(log, log));
    }

    [Fact]
    public void ReportsFirstDifferentDrawFieldAndValues()
    {
        var reference = Log(Draw("\"states\":{\"CULLMODE\":1}"), "{\"kind\":\"Clear\",\"flags\":1}", Draw("\"states\":{\"ZENABLE\":1,\"CULLMODE\":1}"), Draw("\"object\":1"));
        var actual = Log(Draw("\"states\":{\"CULLMODE\":1}"), "{\"kind\":\"Clear\",\"flags\":1}", Draw("\"states\":{\"ZENABLE\":1,\"CULLMODE\":3}"), Draw("\"object\":2"));

        var difference = Different(reference, actual);

        Assert.Equal((1, "states.CULLMODE", "1", "3"), (difference.Draw, difference.Field, difference.Reference, difference.Actual));
    }

    [Fact]
    public void DifferenceOutsideADraw_NamesTheNextDraw()
    {
        var difference = Different(
            Log(Draw("\"object\":1"), """{"kind":"Clear","color":1}""", Draw("\"object\":1")),
            Log(Draw("\"object\":1"), """{"kind":"Clear","color":2}""", Draw("\"object\":1")));

        Assert.Equal((1, "color"), (difference.Draw, difference.Field));
    }

    [Theory]
    [InlineData("1.0", "1.00009", true)]
    [InlineData("1.0", "1.0002", false)]
    [InlineData("0.0", "0.00009", true)]
    [InlineData("0.0", "0.0002", false)]
    [InlineData("10000.0", "10000.9", true)]
    [InlineData("10000.0", "10002.0", false)]
    [InlineData("1.0", "1", true)]
    [InlineData("1.0", "2", false)]
    [InlineData("1000000", "1000001", false)]
    [InlineData("4294967295", "4294967295", true)]
    [InlineData("\"NaN\"", "\"NaN\"", true)]
    [InlineData("\"NaN\"", "0.0", false)]
    [InlineData("null", "0", false)]
    [InlineData("true", "false", false)]
    public void Values(string reference, string actual, bool equal)
    {
        var difference = FrameLogCompare.Compare(Log(Draw($"\"world\":[0.5,{reference}]")), Log(Draw($"\"world\":[0.5,{actual}]")));

        Assert.Equal(equal, difference is null);
        Assert.Equal(equal ? null : "world[1]", difference?.Field);
    }

    [Fact]
    public void ArraysOfDifferentLength_Differ()
    {
        Assert.Equal("world", Different(Log(Draw("\"world\":[1.0,2.0]")), Log(Draw("\"world\":[1.0]"))).Field);
    }

    [Fact]
    public void Ids_AreComparedAsAMapping()
    {
        static string Ids(int target, int first, int second) =>
            Log(Draw($$"""
                "renderTargets":[{"id":{{target}}}],"textures":[{"id":{{first}}},{"id":{{second}}}]
                """));

        Assert.Null(FrameLogCompare.Compare(Ids(1, 2, 1), Ids(70, 5, 70)));
        Assert.Equal("textures[1].id", Different(Ids(1, 2, 1), Ids(70, 5, 5)).Field);    // one id became another
        Assert.Equal("textures[1].id", Different(Ids(1, 2, 3), Ids(70, 5, 70)).Field);    // two ids became one
    }

    [Fact]
    public void MissingAndExtraDraws_Differ()
    {
        var one = Log(Draw("\"object\":1"));
        var two = Log(Draw("\"object\":1"), Draw("\"object\":1"));

        Assert.Equal((1, "kind", "Draw"), (Different(two, one).Draw, Different(two, one).Field, Different(two, one).Reference));
        Assert.Equal((1, "kind", "Draw"), (Different(one, two).Draw, Different(one, two).Field, Different(one, two).Actual));
        Assert.Equal("kind", Different(one, Log()).Field);
    }

    [Fact]
    public void EventsInAnotherOrder_Differ()
    {
        const string clear = """{"kind":"Clear","flags":1}""";
        var draw = Draw("\"object\":1");

        Assert.Equal("kind", Different(Log(clear, draw), Log(draw, clear)).Field);
    }

    [Fact]
    public void AbsentFields_AreListedAndNeverSilentlyEqual()
    {
        var reference = Log(Draw("""
            "object":1,"states":{"CULLMODE":1,"FOGENABLE":0},"textures":[{"id":1,"levels":1},{"id":2,"levels":1}]
            """));
        var actual = Log(Draw("""
            "object":1,"states":{"CULLMODE":1},"textures":[{"id":1},{"id":2}],"extra":5
            """));

        Assert.Null(FrameLogCompare.Compare(reference, actual, null, out var notCompared));
        Assert.Equal(["states.FOGENABLE", "textures.levels", "extra"], notCompared);

        var strict = Different(reference, actual);
        Assert.Equal((0, "states.FOGENABLE", "0"), (strict.Draw, strict.Field, strict.Reference));
        Assert.Equal(notCompared, strict.NotCompared);
    }

    [Fact]
    public void RealDifference_WinsOverAnEarlierAbsentField()
    {
        var difference = Different(Log(Draw("\"fvf\":1,\"object\":1")), Log(Draw("\"object\":2")));

        Assert.Equal("object", difference.Field);
        Assert.Equal(["fvf"], difference.NotCompared);
    }

    [Fact]
    public void KindOfEventThatOneLogNeverHas_IsListed()
    {
        var reference = Log("""{"kind":"Clear","flags":1}""", Draw("\"object\":1"));

        Assert.Null(FrameLogCompare.Compare(reference, Log(Draw("\"object\":1")), null, out var notCompared));
        Assert.Equal(["kind=Clear"], notCompared);
    }

    [Theory]
    [InlineData("states.CULLMODE", true)]
    [InlineData("states", false)]
    [InlineData("textures.format", true)]
    [InlineData("textures", false)]
    [InlineData("object", true)]
    public void OnlyChosenFieldsAreCompared(string field, bool equal)
    {
        var reference = Log(Draw("""
            "object":1,"states":{"CULLMODE":1,"FOGENABLE":0},"textures":[{"format":21,"levels":1}]
            """));
        var actual = Log(Draw("""
            "object":1,"states":{"CULLMODE":1,"FOGENABLE":1},"textures":[{"format":21,"levels":2}]
            """));

        Assert.Equal(equal, FrameLogCompare.Compare(reference, actual, [field], out var notCompared) is null);
        Assert.Empty(notCompared);
    }

    [Fact]
    public void ChosenFieldThatNoLogHas_IsListed()
    {
        var log = Log(Draw("\"object\":1"));

        Assert.Null(FrameLogCompare.Compare(log, log, ["object", "CULMODE"], out var notCompared));
        Assert.Equal(["CULMODE"], notCompared);
    }

    private static string WithHeader(string header) => $$"""{{{header}},"events":[{{Draw("\"object\":1")}}]}""";

    [Theory]
    [InlineData("\"presentSource\":[0,0,1280,720]", "\"presentSource\":[0,0,1280,721]", "presentSource[3]")]
    [InlineData("\"backBuffer\":{\"format\":22}", "\"backBuffer\":{\"format\":21}", "backBuffer.format")]
    [InlineData("\"backBuffer\":null", "\"version\":1", "backBuffer")]
    [InlineData("\"dumps\":[{\"file\":\"rt_0.bin\"}]", "\"dumps\":[{\"file\":\"rt_1.bin\"}]", "dumps[0].file")]
    public void FieldsOutsideTheEvents_AreCompared(string reference, string actual, string field)
    {
        var difference = Different(WithHeader(reference), WithHeader(actual));

        Assert.Equal((1, field), (difference.Draw, difference.Field));
    }

    [Fact]
    public void DumpsOfOnlyOneLog_AreListed()
    {
        var with = WithHeader("""
            "dumps":[{"file":"rt_0.bin"}]
            """);
        var without = WithHeader("""
            "dumps":[]
            """);

        Assert.Null(FrameLogCompare.Compare(with, without, null, out var notCompared));
        Assert.Equal(["dumps"], notCompared);
        Assert.Equal("dumps", Different(without, with).Field);
        Assert.Null(FrameLogCompare.Compare(with, without, ["object"], out notCompared));
        Assert.Empty(notCompared);
    }

    [Fact]
    public void LogsWithoutDraws_AreNotSilentlyEqual()
    {
        Assert.NotNull(FrameLogCompare.Compare(Log(), Log()));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{"events":[1]}""")]
    [InlineData("""{"events":[{"draw":0}]}""")]
    public void BrokenLog_IsReported(string broken)
    {
        Assert.Throws<FormatException>(() => FrameLogCompare.Compare(Log(Draw("\"object\":1")), broken));
        Assert.Throws<FormatException>(() => FrameLogCompare.Compare(broken, Log(Draw("\"object\":1"))));
    }
}
