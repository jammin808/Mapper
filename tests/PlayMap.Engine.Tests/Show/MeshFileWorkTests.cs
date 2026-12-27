using System.Globalization;
using PlayMap.Core.Geometry;
using PlayMap.Core.Model;
using PlayMap.Engine.Site;
using PlayMap.Engine.Tests.Drawing;
using PlayMap.Engine.Tests.Facade;

namespace PlayMap.Engine.Tests.Show;

/// <summary>What a small glTF can ask of the line that names it and of the load: a few kilobytes of it, read over and over, are work without
/// end unless what is read again is counted, whether or not it leads to anything.</summary>
public sealed class MeshFileWorkTests
{
    private const string Head = "{\"asset\":{\"version\":\"2.0\"},\"scenes\":[{\"nodes\":[0]}],";

    private static string Of(string one, int n) => string.Join(',', Enumerable.Repeat(one, n));

    /// <summary>One node many times under another, itself with many children that are not there.</summary>
    private static string Absent(int again, int children) => Head + $"\"nodes\":[{{\"children\":[{Of("1", again)}]}},{{\"children\":[{Of("9", children)}]}}]}}";

    public static TheoryData<string, string> Costly => new()
    {
        { "children that are not there", Absent(4000, 55_000) },
        { "parts that hold nothing", Head.Replace("[0]", $"[{string.Join(',', Enumerable.Range(0, 4000))}]", StringComparison.Ordinal)
            + $"\"nodes\":[{Of("{\"mesh\":0}", 4000)}],\"meshes\":[{{\"primitives\":[{Of("{}", 2000)}]}}]}}" },
    };

    /// <summary>Such a file is left to the load, and the line and the one behind it are answered.</summary>
    [Theory]
    [MemberData(nameof(Costly))]
    public async Task ASmallGltfThatAsksForMuchWorkHoldsNoLine(string what, string json)
    {
        await using var rig = new SiteRig();
        await File.WriteAllTextAsync(rig.File("much.gltf"), json);
        Assert.InRange(new FileInfo(rig.File("much.gltf")).Length, 1, 1 << 17);
        var add = rig.Run(Add("much.gltf"));
        Assert.True((await rig.Run("BLACKOUT ON").WaitAsync(TimeSpan.FromSeconds(10))).Ok, what);
        Assert.True((await add.WaitAsync(TimeSpan.FromSeconds(10))).Ok, what);
        Assert.Equal(0, rig.Engine.Meshes.Loads);
    }

    public static TheoryData<string, string> Padded
    {
        get
        {
            var again = Of("1", 4000);
            var junk = Of("0", 50_000);
            var keys = string.Join(',', Enumerable.Range(0, 7000).Select(i => string.Create(CultureInfo.InvariantCulture, $"\"k{i}\":0")));
            string Placed(string node, string mesh, string accessor) => Head + $"\"nodes\":[{{\"children\":[{again}]}},{node}],\"meshes\":[{mesh}],\"accessors\":[{accessor}]}}";
            const string Node = "{\"mesh\":0}", Mesh = "{\"primitives\":[{\"attributes\":{\"POSITION\":0}}]}", Accessor = "{\"componentType\":5126,\"count\":0,\"type\":\"VEC3\"}";
            return new()
            {
                { "a matrix of many numbers", Placed("{\"matrix\":[" + junk + "]}", Mesh, Accessor) },
                { "a node of many keys", Placed("{\"mesh\":0," + keys + "}", Mesh, Accessor) },
                { "a part of many keys", Placed(Node, "{\"primitives\":[{\"attributes\":{\"POSITION\":0}," + keys + "}]}", Accessor) },
                { "attributes of many keys", Placed(Node, "{\"primitives\":[{\"attributes\":{\"POSITION\":0," + keys + "}}]}", Accessor) },
                { "values of many keys", Placed(Node, Mesh, "{\"componentType\":5126,\"count\":0,\"type\":\"VEC3\"," + keys + "}") },
            };
        }
    }

    /// <summary>What a node, a part or its values say is read once however often they are placed, so that a file judged whole is judged in a
    /// moment.</summary>
    [Theory]
    [MemberData(nameof(Padded))]
    public async Task WhatIsPlacedManyTimesIsReadOnce(string what, string json)
    {
        await using var rig = new SiteRig();
        await File.WriteAllTextAsync(rig.File("padded.gltf"), json);
        Assert.InRange(new FileInfo(rig.File("padded.gltf")).Length, 1, 1 << 17);
        var path = rig.File("padded.gltf");
        // The first pays for the code's compiling.
        MeshIO.LoadOfShowAtOnce(path, SurveyImporter.Most);
        var began = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(MeshIO.LoadOfShowAtOnce(path, SurveyImporter.Most)!.Mesh!.TriangleCount > 0);
        Assert.True(began.ElapsedMilliseconds < 400, string.Create(CultureInfo.InvariantCulture, $"{what}: {began.ElapsedMilliseconds} ms"));
    }

    /// <summary>Every accessor may name one buffer view, and what that says is read once.</summary>
    [Fact]
    public async Task AViewThatManyAccessorsNameIsReadOnce()
    {
        await using var rig = new SiteRig();
        const int Parts = 10_000;
        string Each(Func<int, string> one, int n) => string.Join(',', Enumerable.Range(0, n).Select(one));
        await File.WriteAllTextAsync(rig.File("views.gltf"), Head + "\"nodes\":[{\"mesh\":0}],\"meshes\":[{\"primitives\":["
            + Each(i => string.Create(CultureInfo.InvariantCulture, $"{{\"attributes\":{{\"POSITION\":{i}}}}}"), Parts)
            + "]}],\"buffers\":[{\"byteLength\":3,\"uri\":\"data:;base64,AAAA\"}],\"bufferViews\":[{\"buffer\":0,\"byteLength\":3,"
            + Each(i => string.Create(CultureInfo.InvariantCulture, $"\"k{i}\":0"), 60_000)
            + $"}}],\"accessors\":[{Of("{\"bufferView\":0,\"componentType\":5126,\"count\":0,\"type\":\"VEC3\"}", Parts)}]}}");
        var began = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(0, MeshIO.LoadOfShow(rig.File("views.gltf"), SurveyImporter.Most, null).Mesh!.TriangleCount);
        Assert.True(began.Elapsed < TimeSpan.FromSeconds(4), string.Create(CultureInfo.InvariantCulture, $"{began.ElapsedMilliseconds} ms"));
    }

    [Fact]
    public async Task TheLoadCountsWhatLeadsNowhereToo()
    {
        await using var rig = new SiteRig();
        await File.WriteAllTextAsync(rig.File("much.gltf"), Absent(250_000, 250_000));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var why = Assert.ThrowsAny<FormatException>(() => MeshIO.LoadOfShow(rig.File("much.gltf"), SurveyImporter.Most, rig.Folder, stop.Token));
        Assert.Equal("The glTF names nodes more than 1,000,000 times over: a node has one parent and is in no loop, and what it names is there.", why.Message);
    }

    /// <summary>A pipe has no end until something writes to it, and the line would wait for that.</summary>
    [Fact]
    public async Task ABufferThatIsNoFileIsNotOpened()
    {
        if (OperatingSystem.IsWindows())
            return;
        await using var rig = new SiteRig();
        await DrawingFileTests.MakePipe(rig.File("p.bin"));
        await File.WriteAllTextAsync(rig.File("p.gltf"), "{\"asset\":{\"version\":\"2.0\"},\"nodes\":[{\"mesh\":0}],\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0}}]}],"
            + "\"buffers\":[{\"byteLength\":36,\"uri\":\"p.bin\"}],\"bufferViews\":[{\"buffer\":0,\"byteLength\":36}],\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":3,\"type\":\"VEC3\"}]}");
        var add = rig.Run(Add("p.gltf"));
        try
        {
            Assert.True((await rig.Run("BLACKOUT ON").WaitAsync(TimeSpan.FromSeconds(10))).Ok);
        }
        finally
        {
            // What still waits for the pipe is let go, so that the rig can close.
            if (!add.IsCompleted)
                await File.WriteAllBytesAsync(rig.File("p.bin"), []);
        }
        Assert.Equal("Wall's file p.gltf: A glTF accessor reads past its buffer.", (await add).Payload);
        var asset = new MeshAsset("ms_p", "Wall", MeshOrigin.Imported, "p.gltf", "", "", ParamSet.Empty, 3, 1);
        Assert.Null(rig.Engine.Meshes.Get(asset));
    }

    private static string Add(string file) => $"ADD mesh {{\"name\":\"Wall\",\"origin\":\"Imported\",\"path\":\"{file}\"}}";
}
