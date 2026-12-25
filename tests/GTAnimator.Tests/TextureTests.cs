using System.Numerics;
using GTAnimator.Core;
using GTAnimator.Formats;
using Xunit;

namespace GTAnimator.Tests;

public class TextureTests
{
    private const string Prop = """
        <Drawable>
          <Name>box</Name>
          <ShaderGroup><Shaders><Item>
            <RenderBucket value="0" />
            <Parameters><Item name="DiffuseSampler" type="Texture"><Name>paint</Name></Item></Parameters>
          </Item></Shaders></ShaderGroup>
          <DrawableModelsHigh><Item><Geometries><Item>
            <ShaderIndex value="0" />
            <VertexBuffer>
              <Layout><Position /><Normal /><Colour0 /><TexCoord0 /></Layout>
              <Data>
                -1 0 -1   0 -1 0   255 255 255 255   0 1
                 1 0 -1   0 -1 0   255 255 255 255   1 1
                 0 0  1   0 -1 0   255 255 255 255   0.5 0
              </Data>
            </VertexBuffer>
            <IndexBuffer><Data>0 1 2</Data></IndexBuffer>
          </Item></Geometries></Item></DrawableModelsHigh>
        </Drawable>
        """;

    /// <summary>A 4 x 4 uncompressed .dds of one color.</summary>
    private static byte[] Dds(uint color)
    {
        var file = new byte[128 + 4 * 4 * 4];
        void Put(int at, uint value) => BitConverter.GetBytes(value).CopyTo(file, at);
        Put(0, 0x20534444);
        Put(4, 124);
        Put(12, 4);
        Put(16, 4);
        Put(80, 0x41);
        Put(88, 32);
        Put(92, 0x00FF0000);
        for (var i = 0; i < 16; i++) Put(128 + i * 4, color);
        return file;
    }

    [Fact]
    public void APropFromXmlShowsTheTextureLyingNextToIt()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "box.ydr.xml"), Prop);
            Directory.CreateDirectory(Path.Combine(folder, "box"));
            File.WriteAllBytes(Path.Combine(folder, "box", "paint.dds"), Dds(0xFFFF0000));

            var mesh = Assert.Single(PropSource.FromFile(Path.Combine(folder, "box.ydr.xml")).Meshes);
            Assert.Equal(new Vector2(0.5f, 0), mesh.UVs![2]);
            Assert.Equal(0xFFFF0000, mesh.Texture!.Levels[0].Pixels[0]);

            // Model space to camera space: the model's Z is up, the camera looks along the model's Y.
            var camera = new Matrix4x4(1, 0, 0, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 5, 1);
            var rigid = mesh with { Bones = new int[12], Weights = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0] };
            uint Middle(bool textured) => new Rasterizer()
                .Render([rigid], [Matrix4x4.Identity], camera, 64, 64, 64, textured: textured)[32 * 64 + 32];

            var red = Middle(true);
            Assert.True((red >> 16 & 255) > 100 && (red & 0xFFFF) == 0, $"{red:X8}");
            var grey = Middle(false);
            Assert.True((grey >> 8 & 255) > 80, $"{grey:X8}");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
