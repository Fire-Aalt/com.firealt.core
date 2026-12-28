using System;
using System.Collections.Generic;
using FireAlt.Core.Collections;
using NUnit.Framework;
using Unity.Collections;

namespace FireAlt.Core.Tests
{
    public class UnsafePriorityHeapTests
    {
        [Test]
        public void ArrayConstructor_HeapifiesItemOrdering()
        {
            var items = new[]
            {
                new OrderedValue(4, 40),
                new OrderedValue(1, 20),
                new OrderedValue(3, 30),
                new OrderedValue(1, 10),
                new OrderedValue(2, 50),
            };

            var heap = new UnsafePriorityHeap<OrderedValue>(new NativeArray<OrderedValue>(items, Allocator.Temp), Allocator.Persistent);

            try
            {
                var expected = new[]
                {
                    new OrderedValue(1, 10),
                    new OrderedValue(1, 20),
                    new OrderedValue(2, 50),
                    new OrderedValue(3, 30),
                    new OrderedValue(4, 40),
                };

                for (var i = 0; i < expected.Length; i++)
                {
                    Assert.That(heap.TryDequeue(out var item), Is.True);
                    Assert.That(item, Is.EqualTo(expected[i]));
                }
            }
            finally
            {
                heap.Dispose();
            }
        }

        private readonly struct OrderedValue : IComparable<OrderedValue>, IEquatable<OrderedValue>
        {
            public readonly int Priority;
            public readonly int TieBreaker;

            public OrderedValue(int priority, int tieBreaker)
            {
                Priority = priority;
                TieBreaker = tieBreaker;
            }

            public int CompareTo(OrderedValue other)
            {
                var priorityCompare = Priority.CompareTo(other.Priority);
                return priorityCompare != 0 ? priorityCompare : TieBreaker.CompareTo(other.TieBreaker);
            }

            public bool Equals(OrderedValue other)
            {
                return Priority == other.Priority && TieBreaker == other.TieBreaker;
            }

            public override bool Equals(object obj)
            {
                return obj is OrderedValue other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return (Priority * 397) ^ TieBreaker;
                }
            }
        }
    }
}
