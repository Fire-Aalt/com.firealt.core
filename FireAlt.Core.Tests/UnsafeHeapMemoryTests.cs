using System;
using FireAlt.Core.Collections;
using NUnit.Framework;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace FireAlt.Core.Tests
{
    public class UnsafeHeapMemoryTests
    {
        [Test]
        public void AllocateAndFree_ReusesBestFitBlock_AndTracksRange()
        {
            var heap = new UnsafeHeapMemory(UnsafeUtility.SizeOf<int>(), 4, Allocator.Temp);

            var a = heap.Allocate(4);
            var b = heap.Allocate(3);

            Assert.That(a, Is.EqualTo(new MemoryPtr(0, 4)));
            Assert.That(b, Is.EqualTo(new MemoryPtr(4, 3)));
            Assert.That(heap.TryGetValidRange(out var initialRange), Is.True);
            Assert.That(initialRange, Is.EqualTo(new int2(0, 6)));

            heap.Free(a);
            var c = heap.Allocate(2);

            Assert.That(c, Is.EqualTo(new MemoryPtr(0, 2)));
            Assert.That(heap.TryGetValidRange(out var range), Is.True);
            Assert.That(range, Is.EqualTo(new int2(0, 6)));
        }

        [Test]
        public void ExpandCapacity_PreservesExistingAllocationDataAndIndices()
        {
            var heap = new UnsafeHeapMemory(UnsafeUtility.SizeOf<int>(), 2, Allocator.Temp);
            
            var first = heap.Allocate(2);
            heap.ElementAt<int>(first, 0) = 11;
            heap.ElementAt<int>(first, 1) = 22;

            var second = heap.Allocate(64);
            heap.ElementAt<int>(second, 0) = 101;
            heap.ElementAt<int>(second, 63) = 202;

            Assert.That(first, Is.EqualTo(new MemoryPtr(0, 2)));
            Assert.That(heap.ElementAt<int>(first, 0), Is.EqualTo(11));
            Assert.That(heap.ElementAt<int>(first, 1), Is.EqualTo(22));
            Assert.That(heap.ElementAt<int>(second, 0), Is.EqualTo(101));
            Assert.That(heap.ElementAt<int>(second, 63), Is.EqualTo(202));
        }
    }
}
