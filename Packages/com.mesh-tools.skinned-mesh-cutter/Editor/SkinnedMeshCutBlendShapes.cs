using System;
using System.Collections.Generic;
using UnityEngine;

namespace MeshTools.Dismemberment.Editor
{
    /// <summary>절단선에 닿지 않고 한 출력에 온전히 남은 표정 키만 편집기에서 복사합니다.</summary>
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
    }
}
