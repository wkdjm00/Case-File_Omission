using System.Collections.Generic;
using UnityEngine;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// 렌더링 전용 도형 생성기. GameObject.CreatePrimitive를 사용하지 않으므로
    /// 씬에 Collider를 자동 추가하지 않는다. 이동 충돌은 프리팹에 직접 둔 Collider만 사용한다.
    /// </summary>
    internal static class VisualOnlyMeshFactory
    {
        private static readonly Dictionary<PrimitiveType, Mesh> _visualPrimitiveMeshes =
            new Dictionary<PrimitiveType, Mesh>();

        /// <summary>Unity의 CreatePrimitive는 Collider를 자동 부착하므로, MeshFilter와 MeshRenderer만 구성한다.</summary>
        public static GameObject Create(PrimitiveType type)
        {
            var go = new GameObject(type.ToString());
            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = GetVisualPrimitiveMesh(type);
            go.AddComponent<MeshRenderer>();
            return go;
        }

        private static Mesh GetVisualPrimitiveMesh(PrimitiveType type)
        {
            if (_visualPrimitiveMeshes.TryGetValue(type, out var cached) && cached != null)
                return cached;

            Mesh mesh;
            switch (type)
            {
                case PrimitiveType.Cube: mesh = BuildVisualCubeMesh(); break;
                case PrimitiveType.Quad: mesh = BuildVisualQuadMesh(); break;
                case PrimitiveType.Sphere: mesh = BuildVisualSphereMesh(); break;
                case PrimitiveType.Cylinder: mesh = BuildVisualCylinderMesh(); break;
                case PrimitiveType.Capsule: mesh = BuildVisualCapsuleMesh(); break;
                default: mesh = BuildVisualCubeMesh(); break;
            }

            mesh.name = "VisualOnly_" + type;
            _visualPrimitiveMeshes[type] = mesh;
            return mesh;
        }

        private static Mesh BuildVisualCubeMesh()
        {
            var vertices = new List<Vector3>(24);
            var normals = new List<Vector3>(24);
            var uv = new List<Vector2>(24);
            var triangles = new List<int>(36);

            void AddFace(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
            {
                int start = vertices.Count;
                vertices.AddRange(new[] { a, b, c, d });
                normals.AddRange(new[] { normal, normal, normal, normal });
                uv.AddRange(new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up });
                triangles.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
            }

            const float h = 0.5f;
            AddFace(new Vector3(-h, -h, h), new Vector3(h, -h, h), new Vector3(h, h, h), new Vector3(-h, h, h), Vector3.forward);
            AddFace(new Vector3(h, -h, -h), new Vector3(-h, -h, -h), new Vector3(-h, h, -h), new Vector3(h, h, -h), Vector3.back);
            AddFace(new Vector3(h, -h, h), new Vector3(h, -h, -h), new Vector3(h, h, -h), new Vector3(h, h, h), Vector3.right);
            AddFace(new Vector3(-h, -h, -h), new Vector3(-h, -h, h), new Vector3(-h, h, h), new Vector3(-h, h, -h), Vector3.left);
            AddFace(new Vector3(-h, h, h), new Vector3(h, h, h), new Vector3(h, h, -h), new Vector3(-h, h, -h), Vector3.up);
            AddFace(new Vector3(-h, -h, -h), new Vector3(h, -h, -h), new Vector3(h, -h, h), new Vector3(-h, -h, h), Vector3.down);

            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildVisualQuadMesh()
        {
            var mesh = new Mesh();
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f)
            };
            mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            mesh.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildVisualSphereMesh()
        {
            const int latitudeSegments = 12;
            const int longitudeSegments = 16;
            var ys = new float[latitudeSegments + 1];
            var radii = new float[latitudeSegments + 1];
            var normalYs = new float[latitudeSegments + 1];
            var normalRadii = new float[latitudeSegments + 1];
            for (int i = 0; i <= latitudeSegments; i++)
            {
                float theta = Mathf.PI * i / latitudeSegments;
                ys[i] = 0.5f * Mathf.Cos(theta);
                radii[i] = 0.5f * Mathf.Sin(theta);
                normalYs[i] = Mathf.Cos(theta);
                normalRadii[i] = Mathf.Sin(theta);
            }
            return BuildVisualRingMesh(ys, radii, normalYs, normalRadii, longitudeSegments);
        }

        private static Mesh BuildVisualCapsuleMesh()
        {
            const int hemisphereSegments = 6;
            const int longitudeSegments = 16;
            var ys = new List<float>();
            var radii = new List<float>();
            var normalYs = new List<float>();
            var normalRadii = new List<float>();

            for (int i = 0; i <= hemisphereSegments; i++)
            {
                float theta = Mathf.PI * 0.5f * i / hemisphereSegments;
                ys.Add(0.5f + 0.5f * Mathf.Cos(theta));
                radii.Add(0.5f * Mathf.Sin(theta));
                normalYs.Add(Mathf.Cos(theta));
                normalRadii.Add(Mathf.Sin(theta));
            }

            ys.Add(-0.5f);
            radii.Add(0.5f);
            normalYs.Add(0f);
            normalRadii.Add(1f);

            for (int i = 1; i <= hemisphereSegments; i++)
            {
                float theta = Mathf.PI * 0.5f + Mathf.PI * 0.5f * i / hemisphereSegments;
                ys.Add(-0.5f + 0.5f * Mathf.Cos(theta));
                radii.Add(0.5f * Mathf.Sin(theta));
                normalYs.Add(Mathf.Cos(theta));
                normalRadii.Add(Mathf.Sin(theta));
            }

            return BuildVisualRingMesh(ys.ToArray(), radii.ToArray(), normalYs.ToArray(), normalRadii.ToArray(), longitudeSegments);
        }

        private static Mesh BuildVisualRingMesh(float[] ys, float[] radii, float[] normalYs, float[] normalRadii, int segments)
        {
            var vertices = new List<Vector3>((segments + 1) * ys.Length);
            var normals = new List<Vector3>((segments + 1) * ys.Length);
            var uv = new List<Vector2>((segments + 1) * ys.Length);
            var triangles = new List<int>(segments * Mathf.Max(0, ys.Length - 1) * 6);

            for (int row = 0; row < ys.Length; row++)
            {
                for (int i = 0; i <= segments; i++)
                {
                    float u = i / (float)segments;
                    float angle = u * Mathf.PI * 2f;
                    float x = Mathf.Cos(angle);
                    float z = Mathf.Sin(angle);
                    vertices.Add(new Vector3(x * radii[row], ys[row], z * radii[row]));
                    normals.Add(new Vector3(x * normalRadii[row], normalYs[row], z * normalRadii[row]).normalized);
                    uv.Add(new Vector2(u, 1f - row / (float)Mathf.Max(1, ys.Length - 1)));
                }
            }

            for (int row = 0; row < ys.Length - 1; row++)
            {
                int rowStart = row * (segments + 1);
                int nextStart = (row + 1) * (segments + 1);
                for (int i = 0; i < segments; i++)
                {
                    int a = rowStart + i;
                    int b = a + 1;
                    int c = nextStart + i + 1;
                    int d = nextStart + i;
                    triangles.AddRange(new[] { a, b, c, a, c, d });
                }
            }

            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildVisualCylinderMesh()
        {
            const int segments = 16;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();

            for (int i = 0; i <= segments; i++)
            {
                float u = i / (float)segments;
                float angle = u * Mathf.PI * 2f;
                float x = Mathf.Cos(angle) * 0.5f;
                float z = Mathf.Sin(angle) * 0.5f;
                var normal = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                vertices.Add(new Vector3(x, 0.5f, z));
                vertices.Add(new Vector3(x, -0.5f, z));
                normals.Add(normal);
                normals.Add(normal);
                uv.Add(new Vector2(u, 1f));
                uv.Add(new Vector2(u, 0f));
            }

            for (int i = 0; i < segments; i++)
            {
                int top = i * 2;
                int bottom = top + 1;
                int nextTop = top + 2;
                int nextBottom = top + 3;
                triangles.AddRange(new[] { top, nextTop, nextBottom, top, nextBottom, bottom });
            }

            AddCylinderCap(0.5f, true, segments, vertices, normals, uv, triangles);
            AddCylinderCap(-0.5f, false, segments, vertices, normals, uv, triangles);

            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddCylinderCap(float y, bool top, int segments, List<Vector3> vertices, List<Vector3> normals,
            List<Vector2> uv, List<int> triangles)
        {
            int center = vertices.Count;
            vertices.Add(new Vector3(0f, y, 0f));
            normals.Add(top ? Vector3.up : Vector3.down);
            uv.Add(new Vector2(0.5f, 0.5f));

            int firstRing = vertices.Count;
            for (int i = 0; i <= segments; i++)
            {
                float angle = i / (float)segments * Mathf.PI * 2f;
                float x = Mathf.Cos(angle) * 0.5f;
                float z = Mathf.Sin(angle) * 0.5f;
                vertices.Add(new Vector3(x, y, z));
                normals.Add(top ? Vector3.up : Vector3.down);
                uv.Add(new Vector2(x + 0.5f, z + 0.5f));
            }

            for (int i = 0; i < segments; i++)
            {
                int current = firstRing + i;
                int next = current + 1;
                if (top) triangles.AddRange(new[] { center, next, current });
                else triangles.AddRange(new[] { center, current, next });
            }
        }

    }
}
