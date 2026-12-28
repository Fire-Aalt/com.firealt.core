using System;
using FireAlt.Core.Collections;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

namespace FireAlt.Core.Tests
{
    public class UnsafeBitMaskRangeTests
    {
        [Test]
        public void SparseIndicesAcrossMultipleLevels_ReturnCorrectBounds()
        {
            var range = new UnsafeBitMaskRange(8192, Allocator.Persistent);

            try
            {
                range.Set(3);
                range.Set(4097);
                range.Set(8188);

                Assert.That(range.LevelCount, Is.EqualTo(3));
                Assert.That(range.TryGetFirstSet(out var first), Is.True);
                Assert.That(first, Is.EqualTo(3));
                Assert.That(range.TryGetLastSet(out var last), Is.True);
                Assert.That(last, Is.EqualTo(8188));
                Assert.That(range.TryGetRange(out var start, out var end), Is.True);
                Assert.That(start, Is.EqualTo(3));
                Assert.That(end, Is.EqualTo(8188));
            }
            finally
            {
                range.Dispose();
            }
        }
    }
}
