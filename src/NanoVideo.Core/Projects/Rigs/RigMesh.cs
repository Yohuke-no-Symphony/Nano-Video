namespace NanoVideo.Core.Projects;

public sealed record RigMesh(RigVertex[] Vertices, int[] Indices)
{
    public static RigMesh Grid(Guid boneId, Vector2 origin, Vector2 size, int columns = 1, int rows = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columns);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rows);
        var vertices = new RigVertex[checked((columns + 1) * (rows + 1))];
        var indices = new int[checked(6 * columns * rows)];
        var stride = columns + 1;
        var face = 0;
        for (var y = 0; y <= rows; y++)
        {
            for (var x = 0; x <= columns; x++)
            {
                var uv = new Vector2((double)x / columns, (double)y / rows);
                var i = y * stride + x;
                vertices[i] = new(origin + uv * size, uv, [new(boneId, 1)]);
                if (x < columns && y < rows)
                {
                    indices[face++] = i;
                    indices[face++] = i + 1;
                    indices[face++] = i + stride;
                    indices[face++] = i + stride;
                    indices[face++] = i + 1;
                    indices[face++] = i + stride + 1;
                }
            }
        }
        return new(vertices, indices);
    }
}
