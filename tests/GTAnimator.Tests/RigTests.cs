using System.Numerics;
using GTAnimator.Automation;
using GTAnimator.Core;
using Xunit;

namespace GTAnimator.Tests;

public class RigTests
{
    private static (Vector3 X, Vector3 Y, Vector3 Z) Axes(FakeWorld w, int bone, int frame) =>
        Rig.WorldAxes(w.Skeleton!.World(w.Clip, frame)[bone]);

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True((expected - actual).Length() < 1e-4, $"expected {expected}, got {actual}");

    private static Vector3 Turn(Vector3 v, Vector3 axis, float degrees) =>
        Vector3.Transform(v, Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), degrees * MathF.PI / 180f));

    [Theory]
    [InlineData(90)]
    [InlineData(-37.5f)]
    [InlineData(180)]
    public void WorldSpaceTurnsTheBoneAroundTheWorldAxis(float degrees)
    {
        var world = new FakeWorld();
        var before = Axes(world, FakeWorld.Arm, 0);
        var axis = new Vector3(0.3f, -1, 0.5f);

        Rig.Rotate(world.Skeleton!, world.Clip, FakeWorld.Arm, axis, degrees, RotationSpace.World, 0, 0, false, false);

        var after = Axes(world, FakeWorld.Arm, 0);
        Near(Turn(before.X, axis, degrees), after.X);
        Near(Turn(before.Y, axis, degrees), after.Y);
        Near(Turn(before.Z, axis, degrees), after.Z);
    }

    [Fact]
    public void LocalSpaceKeepsTheBonesOwnAxisFixed()
    {
        var world = new FakeWorld();
        var before = Axes(world, FakeWorld.Arm, 0);

        Rig.Rotate(world.Skeleton!, world.Clip, FakeWorld.Arm, Vector3.UnitX, 90, RotationSpace.Local, 0, 0, false, false);

        var after = Axes(world, FakeWorld.Arm, 0);
        Near(before.X, after.X);
        Near(Turn(before.Y, before.X, 90), after.Y);
        Near(Turn(before.Z, before.X, 90), after.Z);
    }

    [Fact]
    public void ParentSpaceTurnsAroundTheParentsAxis()
    {
        var world = new FakeWorld();
        var parent = Axes(world, FakeWorld.Shoulder, 0);
        var before = Axes(world, FakeWorld.Arm, 0);

        Rig.Rotate(world.Skeleton!, world.Clip, FakeWorld.Arm, Vector3.UnitZ, 60, RotationSpace.Parent, 0, 0, false, false);

        var after = Axes(world, FakeWorld.Arm, 0);
        Near(Turn(before.X, parent.Z, 60), after.X);
        Near(Turn(before.Y, parent.Z, 60), after.Y);
    }

    [Fact]
    public void TheBonesOwnPositionDoesNotMove()
    {
        var world = new FakeWorld();
        var before = world.Skeleton!.World(world.Clip, 0)[FakeWorld.Arm].Translation;
        Rig.Rotate(world.Skeleton, world.Clip, FakeWorld.Arm, Vector3.UnitY, 90, RotationSpace.World, 0, 0, false, false);
        Near(before, world.Skeleton.World(world.Clip, 0)[FakeWorld.Arm].Translation);
    }

    [Fact]
    public void RampGrowsFromNothingToTheFullAngleAndHoldKeepsIt()
    {
        var world = new FakeWorld();
        var rest = Axes(world, FakeWorld.Arm, 0);

        Rig.Rotate(world.Skeleton!, world.Clip, FakeWorld.Arm, Vector3.UnitZ, 90, RotationSpace.World, 0, 20, ramp: true, hold: true);

        Near(rest.X, Axes(world, FakeWorld.Arm, 0).X);
        Near(Turn(rest.X, Vector3.UnitZ, 45), Axes(world, FakeWorld.Arm, 10).X);
        Near(Turn(rest.X, Vector3.UnitZ, 90), Axes(world, FakeWorld.Arm, 20).X);
        Near(Turn(rest.X, Vector3.UnitZ, 90), Axes(world, FakeWorld.Arm, 30).X);
    }

    [Fact]
    public void RampUsesTheFullAngleEvenPastOneEighty()
    {
        var world = new FakeWorld();
        var rest = Axes(world, FakeWorld.Arm, 0);
        Rig.Rotate(world.Skeleton!, world.Clip, FakeWorld.Arm, Vector3.UnitZ, 270, RotationSpace.World, 0, 30, true, false);
        Near(Turn(rest.X, Vector3.UnitZ, 135), Axes(world, FakeWorld.Arm, 15).X);
    }

    [Fact]
    public void AxisWordsAreSeenFromThePed()
    {
        Assert.Equal(-Vector3.UnitX, Rig.Axis("right", RotationSpace.World));
        Assert.Equal(-Vector3.UnitY, Rig.Axis("forward", RotationSpace.World));
        Assert.Equal(Vector3.UnitZ, Rig.Axis("up", RotationSpace.World));
        Assert.Throws<ArgumentException>(() => Rig.Axis("up", RotationSpace.Local));
        Assert.Throws<ArgumentException>(() => Rig.Axis("sideways", RotationSpace.World));
    }

    [Theory]
    [InlineData("SKEL_R_UpperArm", FakeWorld.Arm)]
    [InlineData("skel_r_upperarm", FakeWorld.Arm)]
    [InlineData("right upper arm", FakeWorld.Arm)]
    [InlineData("right arm", FakeWorld.Arm)]
    [InlineData("r shoulder", FakeWorld.Arm)]
    [InlineData("right hand", FakeWorld.Hand)]
    [InlineData("right wrist", FakeWorld.Hand)]
    [InlineData("left arm", 4)]
    [InlineData("11", FakeWorld.Arm)]
    [InlineData("#3", FakeWorld.Hand)]
    [InlineData("root", FakeWorld.Root)]
    public void BonesAreFoundByLooseNames(string query, int expected) =>
        Assert.Equal(expected, BoneResolver.Resolve(new FakeWorld().Skeleton!, query));

    [Fact]
    public void AmbiguousOrUnknownBonesGiveHelpfulErrors()
    {
        var skeleton = new FakeWorld().Skeleton!;
        var ambiguous = Assert.Throws<ArgumentException>(() => BoneResolver.Resolve(skeleton, "arm"));
        Assert.Contains("SKEL_R_UpperArm", ambiguous.Message);
        Assert.Contains("SKEL_L_UpperArm", ambiguous.Message);
        Assert.Contains("list_bones", Assert.Throws<ArgumentException>(() => BoneResolver.Resolve(skeleton, "tail")).Message);
        Assert.Throws<ArgumentException>(() => BoneResolver.Resolve(skeleton, "#99"));
    }
}
