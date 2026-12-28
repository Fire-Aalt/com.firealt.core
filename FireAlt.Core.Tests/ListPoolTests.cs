using System;
using FireAlt.Core.Collections;
using NUnit.Framework;
using Unity.Collections.LowLevel.Unsafe;

namespace FireAlt.Core.Tests
{
    public class ListPoolTests
    {
        [Test]
        public unsafe void NativeThenUnsafe_RentsSameReturnedAllocationFromSharedPool()
        {
            var native = NativeListPool<int>.Rent(4);
            IntPtr nativeBuffer;

            try
            {
                native.List.Add(123);
                nativeBuffer = (IntPtr)native.List.GetUnsafeList()->Ptr;
            }
            finally
            {
                native.Dispose();
            }

            var unsafeList = UnsafeListPool<int>.Rent(1);

            try
            {
                Assert.That((IntPtr)unsafeList.List.Ptr, Is.EqualTo(nativeBuffer));
                Assert.That(unsafeList.List.Length, Is.Zero);
                Assert.That(unsafeList.List.Capacity, Is.GreaterThanOrEqualTo(1));
            }
            finally
            {
                unsafeList.Dispose();
            }
        }
    }
}
