using System;
using System.Collections.Generic;
using FireAlt.Core.Collections;
using NUnit.Framework;
using Unity.Collections;

namespace FireAlt.Core.Tests
{
    public class UnsafePriorityQueueTests
    {
        [Test]
        public void ArrayConstructor_HeapifiesWithoutSequentialEnqueue()
        {
            var items = new[] { 600, 100, 400, 200, 500, 300 };
            var priorities = new[] { 6, 1, 4, 2, 5, 3 };
            var queue = new UnsafePriorityQueue<int>(items, priorities, Allocator.Persistent);

            try
            {
                var expectedItems = new[] { 100, 200, 300, 400, 500, 600 };

                for (var expectedPriority = 1; expectedPriority <= priorities.Length; expectedPriority++)
                {
                    Assert.That(queue.TryDequeue(out var item, out var priority), Is.True);
                    Assert.That(priority, Is.EqualTo(expectedPriority));
                    Assert.That(item, Is.EqualTo(expectedItems[expectedPriority - 1]));
                }
            }
            finally
            {
                queue.Dispose();
            }
        }
    }
}
