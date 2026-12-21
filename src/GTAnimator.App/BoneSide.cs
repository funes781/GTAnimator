namespace GTAnimator.App;

/// <summary>Bone colors by the side of the body: left is green, right is red, the middle is blue.</summary>
internal static class BoneSide
{
    public const string Left = "BoneLeft", Middle = "BoneMiddle", Right = "BoneRight";

    /// <summary>The theme resource with the color of a bone.</summary>
    public static string Resource(string bone) =>
        bone.Contains("_L_", StringComparison.OrdinalIgnoreCase) ? Left
        : bone.Contains("_R_", StringComparison.OrdinalIgnoreCase) ? Right
        : Middle;
}
