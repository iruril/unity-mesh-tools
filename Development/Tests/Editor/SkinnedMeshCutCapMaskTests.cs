using System;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MeshTools.Dismemberment.Editor.Tests
{
    public sealed class SkinnedMeshCutCapMaskTests
    {
        /// <summary>기준 정점이 있는 단면에서도 외피와 나머지 삼각형의 감김 순서를 보존합니다.</summary>
        [Test]
        public void PreservesSurfaceAndBaseVertex()
        {
            var mesh = new Mesh();
            try
            {
                mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up, Vector3.left,
                    Vector3.down, Vector3.back, Vector3.forward };
                mesh.subMeshCount = 2;
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                mesh.SetTriangles(new[] { 0, 1, 2, 2, 1, 3 }, 1, false, 3);
                var mask = new[] { true, true, true, true, true, false, false };

                Assert.Throws<ArgumentException>(() => SkinnedMeshCutCapMask.RemoveMaskedTriangles(mesh, 1, new bool[2]));
                Assert.Throws<ArgumentOutOfRangeException>(() => SkinnedMeshCutCapMask.RemoveMaskedTriangles(mesh, 1, mask, 0));
                Assert.AreEqual(0, SkinnedMeshCutCapMask.RemoveMaskedTriangles(mesh, 1, mask, 3));
                Assert.AreEqual(1, SkinnedMeshCutCapMask.RemoveMaskedTriangles(mesh, 1, mask));
                CollectionAssert.AreEqual(new[] { 0, 1, 2 }, mesh.GetTriangles(0));
                CollectionAssert.AreEqual(new[] { 5, 4, 6 }, mesh.GetTriangles(1));
                Assert.AreEqual(3u, mesh.GetBaseVertex(1));
                Assert.AreEqual(0, SkinnedMeshCutCapMask.RemoveMaskedTriangles(mesh, 1, mask));
                Assert.AreEqual(1, SkinnedMeshCutCapMask.RemoveMaskedTriangles(mesh, 1, mask, 1));
                Assert.AreEqual(0u, mesh.GetIndexCount(1));
                Assert.AreEqual(2, mesh.subMeshCount);
                Assert.AreEqual(7, mesh.vertexCount);
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }
    }
}
