using System.Text.Json.Nodes;
using GTAnimator.Automation;
using Xunit;

namespace GTAnimator.Tests;

public class ToolTests
{
    private static JsonObject Args(string json) => JsonNode.Parse(json)!.AsObject();

    private static async Task<JsonNode> Call(ToolSet tools, string name, string json = "{}") => await tools.Call(name, Args(json));

    [Fact]
    public async Task RotatingAnArmNinetyDegreesMovesTheHandAndCanBeUndone()
    {
        var world = new FakeWorld();
        var tools = new ToolSet(world);
        var before = (await Call(tools, "get_bone", """{"bone":"right hand"}"""))["world_position"]!.ToJsonString();

        var result = await Call(tools, "rotate_bone", """{"bone":"right upper arm","axis":"y","degrees":90,"space":"world","frame":0}""");
        Assert.Equal("SKEL_R_UpperArm", result["bone"]!.GetValue<string>());
        var moved = (await Call(tools, "get_bone", """{"bone":"right hand"}"""))["world_position"]!.ToJsonString();
        Assert.NotEqual(before, moved);
        Assert.Equal(1, world.Edits);

        var status = await Call(tools, "undo");
        Assert.True(status["undone"]!.GetValue<bool>());
        Assert.Equal(before, (await Call(tools, "get_bone", """{"bone":"right hand"}"""))["world_position"]!.ToJsonString());
        Assert.False(world.Clip.AnimatedBones.Any());

        await Call(tools, "redo");
        Assert.Equal(moved, (await Call(tools, "get_bone", """{"bone":"right hand"}"""))["world_position"]!.ToJsonString());
    }

    [Fact]
    public async Task BadArgumentsAreRejectedWithoutChangingAnything()
    {
        var world = new FakeWorld();
        var tools = new ToolSet(world);
        await Assert.ThrowsAsync<ArgumentException>(() => Call(tools, "rotate_bone", """{"bone":"right hand","axis":"x","degrees":10,"frame":999}"""));
        await Assert.ThrowsAsync<ArgumentException>(() => Call(tools, "rotate_bone", """{"bone":"right hand","axis":"x"}"""));
        await Assert.ThrowsAsync<ArgumentException>(() => Call(tools, "rotate_bone", """{"bone":"right hand","axis":"x","degrees":"lots"}"""));
        await Assert.ThrowsAsync<ArgumentException>(() => Call(tools, "rotate_bone", """{"bone":"right hand","axis":"x","degrees":5,"frame":10,"end_frame":3}"""));
        await Assert.ThrowsAsync<ArgumentException>(() => Call(tools, "rotate_bone", """{"bone":"right hand","axis":"x","degrees":5,"ramp":true}"""));
        await Assert.ThrowsAsync<ArgumentException>(() => Call(tools, "nonsense"));
        Assert.False(world.Clip.AnimatedBones.Any());
        Assert.Equal(0, world.Edits);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Call(tools, "undo"));
    }

    [Fact]
    public async Task NumbersMayArriveAsStrings()
    {
        var world = new FakeWorld();
        var tools = new ToolSet(world);
        await Call(tools, "rotate_bone", """{"bone":"right hand","axis":"z","degrees":"15.5","frame":"2"}""");
        Assert.True(world.Clip.HasKey(FakeWorld.Hand, 2));
    }

    [Fact]
    public async Task SetRotationWritesTheSameValueAsThePropertiesPanel()
    {
        var world = new FakeWorld();
        var tools = new ToolSet(world);
        await Call(tools, "set_bone_rotation", """{"bone":"SKEL_R_Hand","x":10,"y":20,"z":30,"frame":5,"end_frame":6}""");
        var read = await Call(tools, "get_bone", """{"bone":"SKEL_R_Hand","frame":6}""");
        Assert.Equal(10, read["local_rotation_degrees"]![0]!.GetValue<double>(), 1);
        Assert.Equal(30, read["local_rotation_degrees"]![2]!.GetValue<double>(), 1);
        Assert.Equal(2, world.Clip.KeyFrames(FakeWorld.Hand).Count);

        var removed = await Call(tools, "remove_keys", """{"bone":"SKEL_R_Hand"}""");
        Assert.Equal(2, removed["removed_keys"]!.GetValue<int>());
    }

    [Fact]
    public async Task EditingAfterTheAppSwapsTheClipStartsFreshHistory()
    {
        var world = new FakeWorld();
        var tools = new ToolSet(world);
        await Call(tools, "rotate_bone", """{"bone":"right hand","axis":"z","degrees":5,"frame":0}""");
        world.ReplaceClip(new GTAnimator.Core.AnimationClip("other", 10, 30));
        Assert.False((await Call(tools, "status"))["can_undo"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ListsAreFilteredAndLimited()
    {
        var tools = new ToolSet(new FakeWorld());
        var found = await Call(tools, "list_animations", """{"query":"DANCE"}""");
        Assert.Equal(2, found["total_matches"]!.GetValue<int>());
        var one = await Call(tools, "list_peds", """{"limit":1}""");
        Assert.Single(one["names"]!.AsArray());
    }

    [Fact]
    public async Task ProjectsRoundTrip()
    {
        var world = new FakeWorld();
        var tools = new ToolSet(world);
        await Call(tools, "rotate_bone", """{"bone":"right upper arm","axis":"x","degrees":33,"frame":0,"end_frame":4}""");
        await Call(tools, "set_bone_position", """{"bone":"root","x":1,"y":2,"z":3,"frame":1}""");
        var path = Path.Combine(Path.GetTempPath(), $"gtanimator-test-{Guid.NewGuid():N}{Project.Extension}");
        try
        {
            await Call(tools, "save_project", new JsonObject { ["path"] = path }.ToJsonString());
            var expected = world.Skeleton!.World(world.Clip, 3)[FakeWorld.Hand].Translation;

            world.ReplaceClip(new GTAnimator.Core.AnimationClip("blank", 31, 30));
            await Call(tools, "load_project", new JsonObject { ["path"] = path }.ToJsonString());

            Assert.True((expected - world.Skeleton.World(world.Clip, 3)[FakeWorld.Hand].Translation).Length() < 1e-5);
            Assert.Equal(new System.Numerics.Vector3(1, 2, 3), world.Clip.Position(FakeWorld.Root, 1));
        }
        finally
        {
            File.Delete(path);
        }
        await Assert.ThrowsAsync<ArgumentException>(() => Call(tools, "save_project", """{"path":"C:\\temp\\evil.txt"}"""));
    }
}
