using Xunit;
using GTAnimator.Formats;

namespace GTAnimator.Tests;

public class PropTests
{
    [Fact]
    public void Reads_a_prop_from_drawable_xml()
    {
        var path = Path.Combine(Path.GetTempPath(), $"prop_test_{Guid.NewGuid():N}.ydr.xml");
        File.WriteAllText(path, """
            <Drawable>
              <Name>prop_test</Name>
              <DrawableModelsHigh><Item><Geometries><Item>
                <VertexBuffer>
                  <Layout><Position /><Normal /><Colour0 /></Layout>
                  <Data>
                    0 0 0   0 0 1   255 255 255 255
                    1 0 0   0 0 1   255 255 255 255
                    0 1 0   0 0 1   255 255 255 255
                  </Data>
                </VertexBuffer>
                <IndexBuffer><Data>0 1 2</Data></IndexBuffer>
              </Item></Geometries></Item></DrawableModelsHigh>
            </Drawable>
            """);
        try
        {
            var mesh = Assert.Single(PropSource.FromFile(path).Meshes);
            Assert.Equal(3, mesh.Positions.Length);
            Assert.Equal(new ushort[] { 0, 1, 2 }, mesh.Triangles);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
