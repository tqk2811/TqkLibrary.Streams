using TqkLibrary.Streams;

namespace TestStreams
{
    [TestClass]
    public sealed class Test_BaseInheritStream
    {
        [TestMethod]
        public async Task Test()
        {
            using MemoryStream memoryStream = new();
            BaseInheritStream baseInheritStream = new(memoryStream);

            byte[] buffer = new byte[Random.Shared.Next(100, 200)];
            Random.Shared.NextBytes(buffer);
            byte[] buffer2 = new byte[buffer.Length];


            memoryStream.Write(buffer);
            memoryStream.Seek(0, SeekOrigin.Begin);
            int bytes_read = baseInheritStream.Read(buffer2);
            Assert.AreEqual(buffer.Length, bytes_read);
            Assert.IsTrue(buffer.SequenceEqual(buffer2));


            await memoryStream.WriteAsync(buffer);
            memoryStream.Seek(0, SeekOrigin.Begin);
            bytes_read = await baseInheritStream.ReadAsync(buffer2);
            Assert.AreEqual(buffer.Length, bytes_read);
            Assert.IsTrue(buffer.SequenceEqual(buffer2));
        }

        [TestMethod]
        public void Dispose_DisposeBaseStreamFalse_KeepsBaseOpen()
        {
            using MemoryStream memoryStream = new();
            BaseInheritStream wrapper = new(memoryStream, disposeBaseStream: false);
            wrapper.Dispose();
            Assert.IsTrue(memoryStream.CanRead);
        }

        [TestMethod]
        public void Close_DisposeBaseStreamFalse_KeepsBaseOpen()
        {
            using MemoryStream memoryStream = new();
            BaseInheritStream wrapper = new(memoryStream, disposeBaseStream: false);
            wrapper.Close();
            Assert.IsTrue(memoryStream.CanRead);
        }

        [TestMethod]
        public async Task DisposeAsync_DisposeBaseStreamFalse_KeepsBaseOpen()
        {
            using MemoryStream memoryStream = new();
            BaseInheritStream wrapper = new(memoryStream, disposeBaseStream: false);
            await wrapper.DisposeAsync();
            Assert.IsTrue(memoryStream.CanRead);
        }

        [TestMethod]
        public void Dispose_DisposeBaseStreamTrue_ClosesBase()
        {
            MemoryStream memoryStream = new();
            BaseInheritStream wrapper = new(memoryStream, disposeBaseStream: true);
            wrapper.Dispose();
            Assert.IsFalse(memoryStream.CanRead);
        }

        // Base stream whose synchronous Read/Write are unusable, so APM only works if it is
        // routed through ReadAsync/WriteAsync rather than the Stream default (sync on thread pool).
        sealed class AsyncOnlyMemoryStream : MemoryStream
        {
            public override int Read(byte[] buffer, int offset, int count) => throw new InvalidOperationException("sync Read");
            public override int Read(Span<byte> buffer) => throw new InvalidOperationException("sync Read");
            public override void Write(byte[] buffer, int offset, int count) => throw new InvalidOperationException("sync Write");
            public override void Write(ReadOnlySpan<byte> buffer) => throw new InvalidOperationException("sync Write");
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
                => Task.FromResult(base.Read(buffer, offset, count));
            public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                base.Write(buffer, offset, count);
                return Task.CompletedTask;
            }
        }

        [TestMethod]
        public async Task BeginReadBeginWrite_UseAsyncPathOfBaseStream()
        {
            using AsyncOnlyMemoryStream memoryStream = new();
            using BaseInheritStream wrapper = new(memoryStream, disposeBaseStream: false);
            byte[] payload = new byte[] { 1, 2, 3, 4 };

            await Task.Factory.FromAsync(wrapper.BeginWrite, wrapper.EndWrite, payload, 0, payload.Length, null);
            memoryStream.Position = 0;
            byte[] read = new byte[payload.Length];
            int n = await Task.Factory.FromAsync(wrapper.BeginRead, wrapper.EndRead, read, 0, read.Length, null);

            Assert.AreEqual(payload.Length, n);
            CollectionAssert.AreEqual(payload, read);
        }

        [TestMethod]
        public void BeginRead_GoesThroughSubclassReadAsync_QuotaApplied()
        {
            using AsyncOnlyMemoryStream memoryStream = new();
            memoryStream.SetLength(10);
            using ExchangeLimitStream limit = new(memoryStream, disposeBaseStream: false) { MaxBytesRead = 3 };
            byte[] read = new byte[10];
            IAsyncResult ar = limit.BeginRead(read, 0, read.Length, null, null);
            Assert.AreEqual(3, limit.EndRead(ar));
        }

        sealed class DisposeTrackingStream : MemoryStream
        {
            public bool SyncDisposeCalled;
            public bool AsyncDisposeCalled;
            protected override void Dispose(bool disposing)
            {
                if (disposing && !AsyncDisposeCalled) SyncDisposeCalled = true;
                base.Dispose(disposing);
            }
            public override ValueTask DisposeAsync()
            {
                AsyncDisposeCalled = true;
                return base.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task DisposeAsync_DisposesBaseStreamAsynchronouslyOnly()
        {
            DisposeTrackingStream inner = new();
            BaseInheritStream wrapper = new(inner, disposeBaseStream: true);
            await wrapper.DisposeAsync();
            Assert.IsTrue(inner.AsyncDisposeCalled);
            Assert.IsFalse(inner.SyncDisposeCalled);
        }
    }
}
