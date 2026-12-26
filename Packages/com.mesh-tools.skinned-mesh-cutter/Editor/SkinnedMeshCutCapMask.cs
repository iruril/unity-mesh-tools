using System;
using System.Collections.Generic;
using UnityEngine;

namespace MeshTools.Dismemberment.Editor
{
    /// <summary>절단면의 일부만 열어 두고 원본 표면, 본, 재질 슬롯과 단면 좌표를 보존합니다.</summary>
    public static class SkinnedMeshCutCapMask
    {
        /// <summary>
        /// 출력 메시의 지정된 단면에서 마스킹된 꼭짓점 수가 기준 이상인 삼각형만 제거합니다.
        /// 출력 정점 순서로 마스크를 전달하고, 재질 슬롯을 병합하기 전에 실행합니다.
        /// 반환값은 제거한 삼각형 수입니다.
        /// </summary>
        public static int RemoveMaskedTriangles(Mesh output, int capSubmesh,
            IReadOnlyList<bool> excludedVertices, int requiredCorners = 2)
        {
            if (output == null)
            {
                throw new ArgumentNullException(nameof(output));
            }

            if (capSubmesh < 0 || capSubmesh >= output.subMeshCount)
            {
                throw new ArgumentOutOfRangeException(nameof(capSubmesh));
            }

            if (requiredCorners < 1 || requiredCorners > 3)
            {
                throw new ArgumentOutOfRangeException(nameof(requiredCorners));
            }

            if (excludedVertices == null)
            {
                throw new ArgumentNullException(nameof(excludedVertices));
            }

            if (excludedVertices.Count != output.vertexCount)
            {
                throw new ArgumentException("출력 메시 정점 수와 마스크 길이가 다릅니다.", nameof(excludedVertices));
            }

            if (!output.isReadable || output.GetTopology(capSubmesh) != MeshTopology.Triangles)
            {
                throw new ArgumentException("읽을 수 있는 삼각형 단면이 필요합니다.", nameof(output));
            }

            // 마스크는 메시 전체 정점 기준으로 조회하되 저장할 때는 원래 기준 정점과 감김 순서를 유지합니다.
            int offset = checked((int)output.GetBaseVertex(capSubmesh));
            int[] indices = output.GetTriangles(capSubmesh, false);
            int count = 0;
            for (int i = 0; i < indices.Length; i += 3)
            {
                int marked = 0;
                for (int j = 0; j < 3; j++)
                {
                    if (excludedVertices[offset + indices[i + j]])
                    {
                        marked++;
                    }
                }

                if (marked < requiredCorners)
                {
                    indices[count++] = indices[i];
                    indices[count++] = indices[i + 1];
                    indices[count++] = indices[i + 2];
                }
            }

            // 정점을 건드리지 않아 스킨 가중치와 절단 경계의 대응 관계를 다시 계산할 필요가 없습니다.
            if (count != indices.Length)
            {
                output.SetTriangles(indices, 0, count, capSubmesh, false, offset);
            }

            return (indices.Length - count) / 3;
        }
    }
}
