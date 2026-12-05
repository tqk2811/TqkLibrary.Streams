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
    }
}
