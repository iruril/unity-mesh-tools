using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MeshTools.Dismemberment.Editor.Tests
{
    public sealed class SkinnedMeshCutBlendShapeTests
    {
        /// <summary>출력 정점 순서가 달라도 원본 프레임과 법선을 보존하고 교차 정점은 그대로 둡니다.</summary>
        [Test]
        public void CopiesOnlyWholeShapes()
        {
            var source = new Mesh();
            var output = new Mesh();
            try
            {
                source.vertices = new[] { Vector3.left, Vector3.right, Vector3.up };
                source.uv = new[] { Vector2.left, Vector2.right, Vector2.up };
                output.vertices = new[] { Vector3.up, Vector3.left, Vector3.zero };
                output.uv = new[] { Vector2.up, Vector2.left, Vector2.zero };
                var left = new[] { Vector3.up, Vector3.zero, Vector3.zero };
                var both = new[] { Vector3.up, Vector3.down, Vector3.zero };
                source.AddBlendShapeFrame("A", 30f, left, null, null);
                source.AddBlendShapeFrame("A", 100f, left, left, null);
                source.AddBlendShapeFrame("B", 30f, left, null, null);
                source.AddBlendShapeFrame("B", 100f, both, null, null);

                Assert.IsFalse(SkinnedMeshCutBlendShapes.CopyUncut(source, output, "B"));
                Assert.AreEqual(0, output.blendShapeCount);
                Assert.IsTrue(SkinnedMeshCutBlendShapes.CopyUncut(source, output, "A"));
                Assert.IsFalse(SkinnedMeshCutBlendShapes.CopyUncut(source, output, "A"));
                Assert.AreEqual(2, output.GetBlendShapeFrameCount(0));
                Assert.AreEqual(30f, output.GetBlendShapeFrameWeight(0, 0));
                var offsets = new Vector3[3];
                var normals = new Vector3[3];
                output.GetBlendShapeFrameVertices(0, 1, offsets, normals, null);
                CollectionAssert.AreEqual(new[] { Vector3.zero, Vector3.up, Vector3.zero }, offsets);
                CollectionAssert.AreEqual(offsets, normals);
            }
            finally
            {
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(output);
            }
        }
    }
}
