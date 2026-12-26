using System;
using System.Collections.Generic;
using UnityEngine;

namespace MeshTools.Dismemberment.Editor
{
    /// <summary>원본 키를 편집기에서 온전히 복사하거나 절단선의 교점을 보간하여 복사합니다.</summary>
    public static class SkinnedMeshCutBlendShapes
    {
        /// <summary>이동하는 원본 정점이 모두 보존된 키의 프레임을 추가합니다. 분할된 키는 변경 없이 거부합니다.</summary>
        public static bool CopyUncut(Mesh source, Mesh output, string shapeName)
        {
            if (!source || !output || !source.isReadable || !output.isReadable || source == output)
            {
                throw new ArgumentException("읽을 수 있는 서로 다른 원본과 출력 메시가 필요합니다.");
            }

            int index = source.GetBlendShapeIndex(shapeName);
            if (index < 0 || output.GetBlendShapeIndex(shapeName) >= 0)
            {
                return false;
            }

            // 잘린 모서리의 새 정점을 추정하지 않고 위치와 UV0가 모두 같은 원본만 연결합니다.
            Vector3[] positions = source.vertices;
            Vector2[] uv = source.uv;
            Vector3[] target = output.vertices;
            Vector2[] targetUv = output.uv;
            if (uv.Length != positions.Length || targetUv.Length != target.Length)
            {
                throw new ArgumentException("원본과 출력에 모두 UV0이 필요합니다.");
            }

            var lookup = new Dictionary<(Vector3, Vector2), int>(positions.Length);
            for (int i = 0; i < positions.Length; i++)
            {
                lookup[(positions[i], uv[i])] = i;
            }

            var map = new int[target.Length];
            var present = new bool[positions.Length];
            for (int i = 0; i < target.Length; i++)
            {
                if (lookup.TryGetValue((target[i], targetUv[i]), out int original))
                {
                    map[i] = original;
                    present[original] = true;
                }
                else
                {
                    map[i] = -1;
                }
            }

            var delta = new Vector3[positions.Length];
            var normals = new Vector3[positions.Length];
            var tangents = new Vector3[positions.Length];
            int frames = source.GetBlendShapeFrameCount(index);
            bool moves = false;
            // 한 프레임이라도 경계를 넘으면 출력에 일부 프레임만 남지 않도록 쓰기 전에 중단합니다.
            for (int frame = 0; frame < frames; frame++)
            {
                source.GetBlendShapeFrameVertices(index, frame, delta, null, null);
                for (int i = 0; i < delta.Length; i++)
                {
                    int original = lookup[(positions[i], uv[i])];
                    if (!delta[i].Equals(delta[original]) || (!present[original] && delta[i].sqrMagnitude > 0f))
                    {
                        return false;
                    }

                    moves |= delta[i].sqrMagnitude > 0f;
                }
            }

            if (!moves)
            {
                return false;
            }

            var offsets = new Vector3[target.Length];
            var normalOffsets = new Vector3[target.Length];
            var tangentOffsets = new Vector3[target.Length];
            for (int frame = 0; frame < frames; frame++)
            {
                source.GetBlendShapeFrameVertices(index, frame, delta, normals, tangents);
                for (int i = 0; i < target.Length; i++)
                {
                    int original = map[i];
                    if (original >= 0)
                    {
                        offsets[i] = delta[original];
                        normalOffsets[i] = normals[original];
                        tangentOffsets[i] = tangents[original];
                    }
                }

                output.AddBlendShapeFrame(shapeName, source.GetBlendShapeFrameWeight(index, frame),
                    offsets, normalOffsets, tangentOffsets);
            }

            return true;
        }

        /// <summary>잘린 표면의 원본 모서리를 따라 변형을 보간하고 같은 위치의 단면 경계에도 적용합니다.</summary>
        public static void CopyClipped(Mesh source, Mesh output, int capSubmesh, params string[] names)
        {
            if (!source || !output || source == output || !source.isReadable || !output.isReadable
                || capSubmesh < 0 || capSubmesh >= output.subMeshCount || names == null)
            {
                throw new ArgumentException("읽을 수 있는 원본과 출력, 단면 슬롯과 복사할 키가 필요합니다.");
            }

            var keys = new HashSet<string>();
            foreach (string name in names)
            {
                if (string.IsNullOrEmpty(name) || !keys.Add(name) || source.GetBlendShapeIndex(name) < 0
                    || output.GetBlendShapeIndex(name) >= 0)
                {
                    throw new ArgumentException("누락되었거나 중복된 키입니다. " + name);
                }
            }

            Vector3[] positions = source.vertices;
            Vector2[] uv = source.uv;
            Vector3[] target = output.vertices;
            Vector2[] targetUv = output.uv;
            if (uv.Length != positions.Length || targetUv.Length != target.Length)
            {
                throw new ArgumentException("원본과 출력에 모두 UV0이 필요합니다.");
            }

            var lookup = new Dictionary<(Vector3, Vector2), int>(positions.Length);
            for (int i = 0; i < positions.Length; i++)
            {
                lookup[(positions[i], uv[i])] = i;
            }

            // 캡은 별도 UV와 법선을 사용하므로 먼저 바깥 표면의 위치와 UV로 원본의 대응점을 찾습니다.
            var map = new (int a, int b, float t)[target.Length];
            var surface = new Dictionary<Vector3, int>();
            var visited = new bool[target.Length];
            var caps = new bool[target.Length];
            int[] triangles = source.triangles;
            float scale = Mathf.Max(.0001f, source.bounds.size.magnitude);
            for (int slot = 0; slot < output.subMeshCount; slot++)
            {
                if (slot == capSubmesh)
                {
                    continue;
                }

                foreach (int i in output.GetTriangles(slot))
                {
                    if (visited[i])
                    {
                        continue;
                    }

                    visited[i] = true;
                    surface[target[i]] = i;
                    map[i] = lookup.TryGetValue((target[i], targetUv[i]), out int original)
                        ? (original, original, 0f)
                        : FindEdge(triangles, positions, uv, target[i], targetUv[i], scale);
                }
            }

            foreach (int i in output.GetTriangles(capSubmesh))
            {
                if (visited[i])
                {
                    continue;
                }

                if (!surface.TryGetValue(target[i], out int edge))
                {
                    throw new ArgumentException("원본 표면과 연결되지 않은 단면 정점입니다. " + i);
                }

                caps[i] = true;
                map[i] = map[edge];
            }

            var delta = new Vector3[positions.Length];
            var normal = new Vector3[positions.Length];
            var tangent = new Vector3[positions.Length];
            var offsets = new Vector3[target.Length];
            var normals = new Vector3[target.Length];
            var tangents = new Vector3[target.Length];
            foreach (string name in names)
            {
                int index = source.GetBlendShapeIndex(name);
                int count = source.GetBlendShapeFrameCount(index);
                for (int frame = 0; frame < count; frame++)
                {
                    source.GetBlendShapeFrameVertices(index, frame, delta, normal, tangent);
                    for (int i = 0; i < target.Length; i++)
                    {
                        if (!visited[i] && !caps[i])
                        {
                            continue;
                        }

                        var (a, b, t) = map[i];
                        offsets[i] = Vector3.LerpUnclamped(delta[a], delta[b], t);
                        if (!caps[i])
                        {
                            normals[i] = Vector3.LerpUnclamped(normal[a], normal[b], t);
                            tangents[i] = Vector3.LerpUnclamped(tangent[a], tangent[b], t);
                        }
                    }

                    output.AddBlendShapeFrame(name, source.GetBlendShapeFrameWeight(index, frame),
                        offsets, normals, tangents);
                }
            }
        }

        /// <summary>새 교점에만 원본 모서리를 대조합니다. UV 경계에서는 가장 가까운 섬을 고릅니다.</summary>
        private static (int, int, float) FindEdge(int[] triangles, Vector3[] vertices, Vector2[] uv,
            Vector3 point, Vector2 texcoord, float scale)
        {
            float best = 1e-10f;
            int first = -1;
            int second = -1;
            float fraction = 0f;
            for (int i = 0; i < triangles.Length; i++)
            {
                int a = triangles[i];
                int b = triangles[i % 3 == 2 ? i - 2 : i + 1];
                Vector3 edge = vertices[b] - vertices[a];
                float length = edge.sqrMagnitude;
                if (length <= 0f)
                {
                    continue;
                }

                float t = Mathf.Clamp01(Vector3.Dot(point - vertices[a], edge) / length);
                float error = (vertices[a] + edge * t - point).sqrMagnitude / (scale * scale);
                if (error >= best)
                {
                    continue;
                }

                error += (Vector2.LerpUnclamped(uv[a], uv[b], t) - texcoord).sqrMagnitude;
                if (error < best)
                {
                    best = error;
                    first = a;
                    second = b;
                    fraction = t;
                    if (error == 0f)
                    {
                        break;
                    }
                }
            }

            if (first < 0)
            {
                throw new ArgumentException("원본 모서리와 일치하지 않는 출력 정점입니다. " + point);
            }

            return (first, second, fraction);
        }
    }
}
