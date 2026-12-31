namespace NanoVideo.Core.Projects;

public static class RigMeshTools
{
    public static RigMesh Move(RigMesh mesh, int index, Vector2 position, bool adjustUv)
    {
        var vertices = mesh.Vertices.ToArray();
        var old = vertices[index];
        var uv = old.UV;
        if (adjustUv)
        {
            for (var i = 0; i < mesh.Indices.Length; i += 3)
            {
                var triangle = mesh.Indices.AsSpan(i, 3);
                if (triangle.Contains(index))
                {
                    var a = vertices[triangle[0]];
                    var b = vertices[triangle[1]];
                    var c = vertices[triangle[2]];
                    var (x, y) = Barycentric(position, a.Position, b.Position, c.Position);
                    if (double.IsFinite(x) && double.IsFinite(y))
                    {
                        uv = a.UV + (b.UV - a.UV) * x + (c.UV - a.UV) * y;
                        break;
                    }
                }
            }
        }
        vertices[index] = old with { Position = position, UV = uv };
        return mesh with { Vertices = vertices };
    }

    private static (double X, double Y) Barycentric(Vector2 point, Vector2 a, Vector2 b, Vector2 c)
    {
        static double Det(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;
        var det = Det(b - a, c - a);
        return (Det(point - a, c - a) / det, Det(b - a, point - a) / det);
    }

    public static RigMesh Insert(RigMesh mesh, Vector2 position)
    {
        var vertices = mesh.Vertices;
        var next = vertices.Length;
        for (var i = 0; i < mesh.Indices.Length; i += 3)
        {
            var face = mesh.Indices.AsSpan(i, 3);
            var a = vertices[face[0]];
            var b = vertices[face[1]];
            var c = vertices[face[2]];
            var (x, y) = Barycentric(position, a.Position, b.Position, c.Position);
            var z = 1 - x - y;
            if (!(x >= 0 && y >= 0 && z >= 0 && Math.Max(x, Math.Max(y, z)) < 1))
            {
                continue;
            }
            var weights = a.Weights.Select(w => w with { Weight = w.Weight * z })
                .Concat(b.Weights.Select(w => w with { Weight = w.Weight * x }))
                .Concat(c.Weights.Select(w => w with { Weight = w.Weight * y }))
                .Where(w => w.Weight > 0).GroupBy(w => w.BoneId)
                .Select(g => new RigWeight(g.Key, Math.Min(1, g.Sum(w => w.Weight)))).ToArray();
            var vertex = new RigVertex(position, a.UV * z + b.UV * x + c.UV * y, weights)
            {
                Opacity = Math.Clamp(a.Opacity + (b.Opacity - a.Opacity) * x + (c.Opacity - a.Opacity) * y, 0, 1)
            };
            if (x == 0 || y == 0 || z == 0)
            {
                // Insert a single shared vertex on both sides of an edge to avoid cracks during deformation.
                var first = face[x == 0 ? 2 : y == 0 ? 0 : 1];
                var second = face[x == 0 ? 0 : y == 0 ? 1 : 2];
                List<int> indices = [];
                foreach (var triangle in mesh.Indices.Chunk(3))
                {
                    if (!triangle.Contains(first) || !triangle.Contains(second))
                    {
                        indices.AddRange(triangle);
                        continue;
                    }
                    var other = Array.FindIndex(triangle, id => id != first && id != second);
                    indices.AddRange([triangle[other], triangle[(other + 1) % 3], next,
                        triangle[other], next, triangle[(other + 2) % 3]]);
                }
                return new([.. vertices, vertex], [.. indices]);
            }
            return new([.. vertices, vertex], [.. mesh.Indices[..i], face[0], face[1], next, face[1], face[2], next,
                face[2], face[0], next, .. mesh.Indices[(i + 3)..]]);
        }
        throw RigBinding.Invalid(nameof(RigMesh));
    }

    public static RigMesh Delete(RigMesh mesh, int index) => new(
        mesh.Vertices.Where((_, i) => i != index).ToArray(),
        mesh.Indices.Chunk(3).Where(t => !t.Contains(index)).SelectMany(t => t)
            .Select(i => i > index ? i - 1 : i).ToArray());

    public static RigMesh ToggleTriangle(RigMesh mesh, int a, int b, int c)
    {
        var added = new[] { a, b, c };
        if (added.Distinct().Count() != 3 || added.Any(i => (uint)i >= mesh.Vertices.Length))
        {
            throw RigBinding.Invalid(nameof(RigMesh));
        }
        var rest = mesh.Indices.Chunk(3).Where(face => !face.All(added.Contains)).SelectMany(t => t).ToArray();
        return mesh with { Indices = rest.Length == mesh.Indices.Length ? [.. rest, .. added] : rest };
    }

    public static RigMesh Auto(RigMesh mesh, RigBinding binding, IReadOnlySet<Guid> locked)
    {
        return mesh with { Vertices = mesh.Vertices.Select(v =>
        {
            var weights = binding.Asset.Bones.Select(b =>
            {
                var p = binding.Bind.Joints[b.Id].Inverse(v.Position);
                var distance = RigJoint.Distance(p - new Vector2(Math.Clamp(p.X, 0, b.Length), 0));
                return new RigWeight(b.Id, 1 / (1 + distance * distance));
            });
            return Normalize(v, weights, locked);
        }).ToArray() };
    }

    public static RigVertex Normalize(RigVertex vertex, IEnumerable<RigWeight> proposed, IReadOnlySet<Guid> locked)
    {
        var keep = vertex.Weights.Where(w => locked.Contains(w.BoneId)).ToArray();
        var space = Math.Max(0, 1 - keep.Sum(w => w.Weight));
        var free = proposed.Where(w => !locked.Contains(w.BoneId) && w.Weight > 0).ToArray();
        var total = free.Sum(w => w.Weight);
        if (total == 0 && space > 1e-10)
        {
            return vertex;
        }
        return vertex with { Weights = [.. keep, .. free.Select(w => w with { Weight = space * w.Weight / total })] };
    }

    public static RigVertex Paint(RigVertex vertex, Guid boneId, double value, RigBone[] bones, IReadOnlySet<Guid> locked)
    {
        if (locked.Contains(boneId))
        {
            return vertex;
        }
        var other = vertex.Weights.Where(w => !locked.Contains(w.BoneId) && w.BoneId != boneId && w.Weight > 0).ToArray();
        var target = Math.Clamp(value, 0, Math.Max(0, 1 - vertex.Weights.Where(w => locked.Contains(w.BoneId)).Sum(w => w.Weight)));
        if (other.Length == 0)
        {
            var fallback = bones.FirstOrDefault(b => b.Id != boneId && !locked.Contains(b.Id));
            if (fallback is null)
            {
                return vertex;
            }
            other = [new(fallback.Id, 1)];
        }
        var current = vertex with { Weights = [.. vertex.Weights.Where(w => w.BoneId != boneId), new(boneId, target)] };
        return Normalize(current, other, new HashSet<Guid>(locked) { boneId });
    }

    public static RigMesh Smooth(RigMesh mesh, IReadOnlySet<Guid> locked)
    {
        var neighbors = mesh.Indices.Chunk(3).SelectMany(face => face.SelectMany(i => face.Select(j => (i, j))))
            .ToLookup(p => p.i, p => p.j);
        return mesh with
        {
            Vertices = mesh.Vertices.Select((v, i) => Normalize(v,
                neighbors[i].Distinct().SelectMany(j => mesh.Vertices[j].Weights).GroupBy(w => w.BoneId)
                    .Select(g => new RigWeight(g.Key, g.Sum(w => w.Weight))), locked)).ToArray()
        };
    }
}
