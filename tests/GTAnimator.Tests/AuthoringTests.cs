using System.Numerics;
using System.Text.Json.Nodes;
using GTAnimator.Automation;
using GTAnimator.Core;
using Xunit;

namespace GTAnimator.Tests;

public class AuthoringTests
{
    private static async Task<JsonNode> Call(ToolSet tools, string name, string json = "{}") =>
        await tools.Call(name, JsonNode.Parse(json)!.AsObject());

    private static Vector3 At(Humanoid world, string bone, int frame)
    {
        var skeleton = world.Skeleton!;
        var index = skeleton.Bones.Select((b, i) => (b.Name, i)).Single(x => x.Name == bone).i;
        return skeleton.World(world.Clip, frame)[index].Translation;
    }

    private const string RaiseRightHand = """
        {"keys":[{"frame":0,"rest":true},
          {"frame":20,"right_hand":{"to":{"from":"shoulder","right":0.2,"forward":0.25,"up":0.1},
                                    "elbow":"down","palm":"forward","fingers":"up","shape":"open"}},
          {"frame":30}]}
        """;

    [Fact]
    public async Task AnimatePutsTheHandWhereAskedWithThePalmAndElbowAsAsked()
    {
        var world = new Humanoid();
        var tools = new ToolSet(world);
        var result = await Call(tools, "animate", RaiseRightHand);

        var shoulder = At(world, "SKEL_R_UpperArm", 20);
        var hand = At(world, "SKEL_R_Hand", 20);
        // Right is -X and forward is -Y in model space.
        Assert.True(Vector3.Distance(hand, shoulder + new Vector3(-0.2f, -0.25f, 0.1f)) < 0.002f, hand.ToString());
        Assert.True(At(world, "SKEL_R_Forearm", 20).Z < (shoulder.Z + hand.Z) / 2, "the elbow should hang down");

        var pose = result["keys"]!.AsArray().Single(k => k!["frame"]!.GetValue<int>() == 20)!["hands"]!["right"]!;
        Assert.Equal("forward", pose["palm_faces"]!.GetValue<string>());
        Assert.Equal("up", pose["fingers_point"]!.GetValue<string>());
        Assert.True(pose["elbow_bend_degrees"]!.GetValue<double>() > 0);

        // Between two equal keys nothing moves (no overshoot), and every frame in between has a key.
        Assert.True(Vector3.Distance(At(world, "SKEL_R_Hand", 25), hand) < 0.001f);
        Assert.All(Enumerable.Range(0, 31), frame => Assert.True(world.Clip.HasKey(Humanoid.Index(world, "SKEL_R_UpperArm"), frame)));
    }

    [Fact]
    public async Task AnAnimationStartsStandingWithTheArmsDown()
    {
        var world = new Humanoid();
        await Call(new ToolSet(world), "animate", """{"keys":[{"frame":0,"rest":true}]}""");
        var shoulder = At(world, "SKEL_R_UpperArm", 0);
        var hand = At(world, "SKEL_R_Hand", 0);
        Assert.True(shoulder.Z - hand.Z > 0.45f, hand.ToString());
        Assert.True(MathF.Abs(hand.X - shoulder.X) < 0.15f, hand.ToString());
    }

    [Fact]
    public async Task ALoopEndsWhereItStartsAndIsOneUndoStep()
    {
        var world = new Humanoid();
        var tools = new ToolSet(world);
        var result = await Call(tools, "animate", """
            {"loop":true,"keys":[{"frame":0,"rest":true},
              {"frame":15,"left_hand":{"to":{"from":"head","left":0.3}},"bones":[{"bone":"head","twist":20}]}]}
            """);
        Assert.True(result["loops_cleanly"]!.GetValue<bool>());
        Assert.True(Vector3.Distance(At(world, "SKEL_L_Hand", 0), At(world, "SKEL_L_Hand", 30)) < 0.001f);

        await Call(tools, "undo");
        Assert.False(world.Clip.AnimatedBones.Any());
    }

    [Fact]
    public async Task PlantedFeetStayPutWhileThePelvisDrops()
    {
        var world = new Humanoid();
        var tools = new ToolSet(world);
        await Call(tools, "animate", """
            {"plant_feet":true,"keys":[{"frame":0,"rest":true},
              {"frame":15,"bones":[{"bone":"pelvis","move":{"down":0.2}}]},
              {"frame":30,"rest":true}]}
            """);
        var start = At(world, "SKEL_R_Foot", 0);
        Assert.True(At(world, "SKEL_Pelvis", 15).Z < At(world, "SKEL_Pelvis", 0).Z - 0.19f);
        Assert.True(At(world, "SKEL_Head", 15).Z < At(world, "SKEL_Head", 0).Z - 0.19f, "the upper body comes down too");
        for (var frame = 0; frame <= 30; frame++)
            Assert.True(Vector3.Distance(At(world, "SKEL_R_Foot", frame), start) < 0.005f, $"frame {frame}");
        // The knee bends forwards (-Y) to let the pelvis down.
        Assert.True(At(world, "SKEL_R_Calf", 15).Y < At(world, "SKEL_R_Calf", 0).Y - 0.05f);
    }

    [Fact]
    public async Task APropHeldInTheHandFollowsItAndIsCheckedAgainstTheBody()
    {
        var world = new Humanoid();
        var tools = new ToolSet(world);
        await Call(tools, "animate", RaiseRightHand);
        var attached = await Call(tools, "attach_prop", """
            {"name":"box","bone":"right hand","at":{"from":"chest","right":0.5},"axes":{"x":"forward","z":"up"}}
            """);
        Assert.Equal(1, attached["size_on_its_own_axes"]!["x"]!.GetValue<double>(), 3);

        // The box is 1 m long on its x axis, which now points forward (-Y); its middle is where asked.
        var skeleton = world.Skeleton!;
        Matrix4x4 Place(int frame) => world.Attachment!.On(skeleton.World(world.Clip, frame)[Humanoid.Index(world, "SKEL_R_Hand")]);
        var chest = At(world, "SKEL_Spine3", 0);
        var middle = Vector3.Transform(new Vector3(0, 0, 0.3f), Place(0));
        Assert.True(Vector3.Distance(middle, chest + new Vector3(-0.5f, 0, 0)) < 0.002f, middle.ToString());
        Assert.True(Vector3.Distance(Vector3.TransformNormal(Vector3.UnitX, Place(0)), -Vector3.UnitY) < 0.001f);
        Assert.True(Vector3.Distance(Vector3.Transform(new Vector3(0, 0, 0.3f), Place(20)), middle) > 0.2f, "it moves with the hand");

        var moved = await Call(tools, "attach_prop", """{"bone":"chest","at":{"from":"chest"},"axes":{"x":"left","z":"up"}}""");
        Assert.Equal("SKEL_Spine3", moved["bone"]!.GetValue<string>());
        var check = await Call(tools, "check_animation");
        Assert.Contains(check["problems"]!.AsArray(), p => p!.GetValue<string>().Contains("prop goes into the torso"));

        await Assert.ThrowsAsync<ArgumentException>(() => Call(tools, "attach_prop", """{"axes":{"x":"up","z":"up"}}"""));
        await Call(tools, "remove_prop");
        Assert.Null(world.Prop);
    }

    [Fact]
    public async Task OnlyChangesTheNamedPartsAndLeavesTheRest()
    {
        var world = new Humanoid();
        var tools = new ToolSet(world);
        await Call(tools, "animate", """
            {"keys":[{"frame":0,"rest":true},{"frame":30,"bones":[{"bone":"SKEL_R_Thigh","bend":-40}],
              "left_hand":{"to":{"from":"head","left":0.3}}}]}
            """);
        var foot = At(world, "SKEL_R_Foot", 30);
        var left = At(world, "SKEL_L_Hand", 30);

        await Call(tools, "animate", """
            {"only":["right_arm"],"loop":true,"keys":[{"frame":0,"right_hand":{"to":{"from":"shoulder","forward":0.4}}}]}
            """);
        Assert.True(Vector3.Distance(At(world, "SKEL_R_Foot", 30), foot) < 0.001f);
        Assert.True(Vector3.Distance(At(world, "SKEL_L_Hand", 30), left) < 0.001f);
        var reach = At(world, "SKEL_R_Hand", 30) - At(world, "SKEL_R_UpperArm", 30);
        Assert.True(Vector3.Distance(reach, new Vector3(0, -0.4f, 0)) < 0.01f, reach.ToString());

        await Assert.ThrowsAsync<ArgumentException>(() => Call(tools, "animate", """
            {"only":["right_arm"],"keys":[{"frame":0,"left_hand":{"to":{"from":"head"}}}]}
            """));
    }

    [Fact]
    public async Task RightStaysThePedsRightInAnAnimationThatFacesTheOtherWay()
    {
        var world = new Humanoid();
        var tools = new ToolSet(world);
        // Animations of the game face +Y; turning the whole ped half round makes one like them.
        await Call(tools, "animate", """{"keys":[{"frame":0,"rest":true,"bones":[{"bone":"root","twist":180}]},{"frame":30}]}""");
        await Call(tools, "animate", """
            {"keys":[{"frame":0,"right_hand":{"to":{"from":"shoulder","right":0.2,"forward":0.3}}},{"frame":30}]}
            """);
        var reach = At(world, "SKEL_R_Hand", 0) - At(world, "SKEL_R_UpperArm", 0);
        Assert.True(Vector3.Distance(reach, new Vector3(0.2f, 0.3f, 0)) < 0.01f, reach.ToString());

        var pose = await Call(tools, "get_pose", """{"frame":0}""");
        var seen = pose["joints"]!["SKEL_R_Hand"]!.AsArray();
        Assert.True(seen[0]!.GetValue<double>() < 0 && seen[1]!.GetValue<double>() < 0, seen.ToJsonString());
    }

    [Fact]
    public async Task AProjectWithoutAPropTakesTheOpenPropAway()
    {
        var world = new Humanoid();
        var tools = new ToolSet(world);
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.gtanim.json");
        try
        {
            await Call(tools, "animate", """{"keys":[{"frame":0,"rest":true}]}""");
            Project.Save(world, path);
            await Call(tools, "attach_prop", """{"name":"box"}""");
            await Project.Load(world, path);
            Assert.Null(world.Prop);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task CheckingReportsAHandInsideTheBodyAndAnUnreachableTarget()
    {
        var world = new Humanoid();
        var tools = new ToolSet(world);
        var inside = await Call(tools, "animate", """
            {"keys":[{"frame":0,"rest":true},{"frame":30,"right_hand":{"to":{"from":"chest"}}}]}
            """);
        Assert.Contains(inside["problems"]!.AsArray(), p => p!.GetValue<string>().Contains("right arm goes into the torso"));

        var far = await Call(tools, "animate", """
            {"clear":true,"keys":[{"frame":0,"rest":true},{"frame":30,"right_hand":{"to":{"from":"shoulder","up":3}}}]}
            """);
        Assert.Contains(far["notes"]!.AsArray(), n => n!.GetValue<string>().Contains("cannot reach"));
    }

    [Theory]
    [InlineData("""{"keys":[{"frame":0,"right_hand":{"too":{}}}]}""")]
    [InlineData("""{"keys":[{"frame":99}]}""")]
    [InlineData("""{"keys":[{"frame":0},{"frame":10,"right_hand":{"palm":"sideways"}}]}""")]
    [InlineData("""{"keys":[]}""")]
    public async Task ABadKeyChangesNothing(string arguments)
    {
        var world = new Humanoid();
        var tools = new ToolSet(world);
        await Assert.ThrowsAsync<ArgumentException>(() => Call(tools, "animate", arguments));
        Assert.False(world.Clip.AnimatedBones.Any());
    }

    [Fact]
    public async Task RenderGivesAPngPicture()
    {
        var world = new Humanoid();
        var tools = new ToolSet(world);
        await Call(tools, "animate", RaiseRightHand);
        var result = await Call(tools, "render", """{"frames":[0,20],"views":["front","right"]}""");
        var png = Convert.FromBase64String(result[ToolSet.ImageField]!.GetValue<string>());
        Assert.Equal(new byte[] { 137, 80, 78, 71 }, png[..4]);
    }

    /// <summary>A standing figure with arms held out, made with awkward local axes on purpose.</summary>
    private sealed class Humanoid : IWorld
    {
        public Humanoid()
        {
            var bones = new List<Bone>();
            var places = new Dictionary<string, (int Index, Vector3 Position, Quaternion Turn)>();
            var random = new Random(7);

            void Add(string name, string? parent, float x, float y, float z)
            {
                var position = new Vector3(x, y, z);
                var turn = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(
                    random.NextSingle() * 6, random.NextSingle() * 6, random.NextSingle() * 6));
                var above = parent is null ? (Index: -1, Position: Vector3.Zero, Turn: Quaternion.Identity) : places[parent];
                var toParent = Quaternion.Inverse(above.Turn);
                places[name] = (bones.Count, position, turn);
                bones.Add(new Bone(name, (ushort)bones.Count, above.Index,
                    Vector3.Transform(position - above.Position, toParent), Quaternion.Concatenate(turn, toParent)));
            }

            Add("SKEL_ROOT", null, 0, 0, 0);
            Add("SKEL_Pelvis", "SKEL_ROOT", 0, 0, 0);
            // As in GTA: the spine hangs beside the pelvis, not on it.
            Add("SKEL_Spine_Root", "SKEL_ROOT", 0, 0, 0);
            Add("SKEL_Spine0", "SKEL_Spine_Root", 0, 0, 0.08f);
            Add("SKEL_Spine1", "SKEL_Spine0", 0, 0, 0.18f);
            Add("SKEL_Spine2", "SKEL_Spine1", 0, 0, 0.28f);
            Add("SKEL_Spine3", "SKEL_Spine2", 0, 0, 0.36f);
            Add("SKEL_Neck_1", "SKEL_Spine3", 0, 0, 0.55f);
            Add("SKEL_Head", "SKEL_Neck_1", 0, 0, 0.66f);
            foreach (var (side, s) in new[] { ("R", -1f), ("L", 1f) })
            {
                Add($"SKEL_{side}_Clavicle", "SKEL_Spine3", s * 0.04f, 0, 0.5f);
                Add($"SKEL_{side}_UpperArm", $"SKEL_{side}_Clavicle", s * 0.2f, 0, 0.48f);
                Add($"SKEL_{side}_Forearm", $"SKEL_{side}_UpperArm", s * 0.35f, 0, 0.26f);
                Add($"SKEL_{side}_Hand", $"SKEL_{side}_Forearm", s * 0.49f, 0, 0.04f);
                // Thumb in front, little finger at the back: palms face down and inwards.
                for (var finger = 0; finger < 5; finger++)
                for (var joint = 0; joint < 3; joint++)
                {
                    var along = 0.05f + joint * 0.025f;
                    Add($"SKEL_{side}_Finger{finger}{joint}", joint == 0 ? $"SKEL_{side}_Hand" : $"SKEL_{side}_Finger{finger}{joint - 1}",
                        s * (0.49f + along * 0.55f), -0.04f + finger * 0.02f, 0.04f - along * 0.83f);
                }
                Add($"SKEL_{side}_Thigh", "SKEL_Pelvis", s * 0.1f, 0, -0.07f);
                Add($"SKEL_{side}_Calf", $"SKEL_{side}_Thigh", s * 0.11f, -0.01f, -0.48f);
                Add($"SKEL_{side}_Foot", $"SKEL_{side}_Calf", s * 0.12f, 0, -0.89f);
            }
            Skeleton = new Skeleton(bones);
        }

        public static int Index(Humanoid world, string bone) =>
            world.Skeleton!.Bones.Select((b, i) => (b.Name, i)).Single(x => x.Name == bone).i;

        public string Mode => "fake";
        public Skeleton? Skeleton { get; }
        public AnimationClip Clip { get; private set; } = new("test", 31, 30);
        public string? PedName => null;
        public PedModel? Model => null;
        public PropModel? Prop { get; private set; }
        public PropAttachment? Attachment { get; private set; }
        public Task<IReadOnlyList<string>> PropNames() => Task.FromResult<IReadOnlyList<string>>(["box"]);
        public void AttachProp(PropAttachment attachment) => Attachment = attachment;
        public void RemoveProp() => (Prop, Attachment) = (null, null);

        /// <summary>A flat box 1 x 0.1 x 0.6 m, like a small TV.</summary>
        public Task LoadProp(string nameOrPath)
        {
            var corners = Enumerable.Range(0, 8).Select(i => new Vector3(
                (i & 1) == 0 ? -0.5f : 0.5f, (i & 2) == 0 ? -0.05f : 0.05f, (i & 4) == 0 ? 0f : 0.6f)).ToArray();
            var mesh = new Mesh(corners, Enumerable.Repeat(Vector3.UnitZ, 8).ToArray(), new int[32], new float[32], [0, 1, 2, 1, 3, 2]);
            (Prop, Attachment) = (new PropModel("box", [mesh]), null);
            return Task.CompletedTask;
        }
        public string? Source => null;
        public int CurrentFrame => 0;
        public int SelectedBone => -1;
        public IReadOnlyList<string> Clips => [];

        public Task<IReadOnlyList<string>> PedNames() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<IReadOnlyList<string>> AnimationNames() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task LoadPed(string name) => Task.CompletedTask;
        public Task LoadAnimation(string dictionaryOrPath, string? clip) => Task.CompletedTask;
        public Task NewAnimation(string name, int frames, int framesPerSecond) => Task.CompletedTask;
        public void ReplaceClip(AnimationClip clip) => Clip = clip;

        public void NotifyEdited()
        {
        }

        public void Seek(int frame)
        {
        }

        public void Select(int bone)
        {
        }
    }
}
