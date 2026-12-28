using System;
using FireAlt.Core.Collections;
using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;

namespace FireAlt.Core.Tests
{
    public class NativeThreadListTests
    {
        private const int JobParallelSlotCap = 32;

        [Test]
        public void ThreadWriter_ParallelJobWritesAcrossSlots_PreservesAllValues()
        {
            var slotCount = Math.Min(JobsUtility.ThreadIndexCount, JobParallelSlotCap);
            var itemsPerSlot = 256;
            var expectedCount = slotCount * itemsPerSlot;

            var list = new NativeThreadList<int>(1, Allocator.Persistent);
            var copied = new NativeList<int>(expectedCount, Allocator.TempJob);

            try
            {
                new WriteThreadSlotsJob
                {
                    Writer = list.AsThreadWriter(),
                    ItemsPerSlot = itemsPerSlot,
                    ValueOffset = 0
                }.ScheduleParallel(slotCount, 1, default).Complete();

                Assert.That(list.Length, Is.EqualTo(expectedCount));
                AssertUniformThreadCounts(list, slotCount, itemsPerSlot);

                list.CopyToListSingle(ref copied, default).Complete();
                Assert.That(copied.Length, Is.EqualTo(expectedCount));
                AssertContainsUniqueContiguousValues(copied, 0, expectedCount);
            }
            finally
            {
                copied.Dispose();
                list.Dispose();
            }
        }

        private static void AssertUniformThreadCounts(NativeThreadList<int> list, int slotCount, int expectedPerSlot)
        {
            for (var i = 0; i < slotCount; i++)
            {
                Assert.That(list.GetBlockCount(i), Is.EqualTo(expectedPerSlot), $"Unexpected block count for slot {i}");
            }
        }

        private static void AssertContainsUniqueContiguousValues(NativeList<int> values, int offset, int count)
        {
            var seen = new bool[count];
            var max = offset + count;

            for (var i = 0; i < values.Length; i++)
            {
                var value = values[i];
                Assert.That(value, Is.GreaterThanOrEqualTo(offset));
                Assert.That(value, Is.LessThan(max));

                var idx = value - offset;
                Assert.That(seen[idx], Is.False, $"Duplicate value {value}");
                seen[idx] = true;
            }

            for (var i = 0; i < seen.Length; i++)
            {
                Assert.That(seen[i], Is.True, $"Missing value {offset + i}");
            }
        }

        private struct WriteThreadSlotsJob : IJobFor
        {
            public NativeThreadList<int>.ThreadWriter Writer;
            public int ItemsPerSlot;
            public int ValueOffset;

            public void Execute(int slotIndex)
            {
                var baseValue = ValueOffset + slotIndex * ItemsPerSlot;
                for (var i = 0; i < ItemsPerSlot; i++)
                {
                    var value = baseValue + i;
                    Writer.Add(in value, slotIndex);
                }
            }
        }
    }
}
