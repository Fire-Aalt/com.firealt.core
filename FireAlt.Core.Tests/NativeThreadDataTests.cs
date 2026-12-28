using FireAlt.Core.Collections;
using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs.LowLevel.Unsafe;

namespace FireAlt.Core.Tests
{
    public class NativeThreadDataTests
    {
        [Test]
        public void ThreadWriterAndReader_CurrentThreadSlot_RoundTrip()
        {
            var data = new NativeThreadData<TestData>(Allocator.Persistent);

            try
            {
                var writer = data.AsThreadWriter();
                var first = new TestData { A = 11, B = 22 };

                writer.Set(in first);
                var pointerValue = data.GetThreadDataRef(0);
                Assert.That(pointerValue.A, Is.EqualTo(11));
                Assert.That(pointerValue.B, Is.EqualTo(22));

                ref var valueRef = ref writer.GetRef();
                valueRef.A = 33;
                valueRef.B = 44;

                var reader = data.AsThreadReader();
                var read = reader.Get();
                Assert.That(read.A, Is.EqualTo(33));
                Assert.That(read.B, Is.EqualTo(44));
            }
            finally
            {
                data.Dispose();
            }
        }

        private struct TestData
        {
            public int A;
            public int B;
        }
    }
}
