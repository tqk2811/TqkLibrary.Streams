using TqkLibrary.Streams;

namespace TestStreams
{
    [TestClass]
    public sealed class Test_ExchangeLimitStream
    {
        [TestMethod]
        public void Test()
        {
            using MemoryStream memoryStream = new();
            ExchangeLimitStream exchangeLimitStream = new(memoryStream);
            exchangeLimitStream.MaxBytesRead = 100;
            exchangeLimitStream.MaxBytesWrite = 100;


            byte[] buffer = new byte[(int)exchangeLimitStream.MaxBytesWrite];
            Random.Shared.NextBytes(buffer);


            exchangeLimitStream.Write(buffer);
            Assert.AreEqual((long)exchangeLimitStream.MaxBytesWrite, memoryStream.Length);



            memoryStream.Seek(0, SeekOrigin.Begin);
            byte[] readSource = new byte[Random.Shared.Next(200, 400)];
            Random.Shared.NextBytes(readSource);
            memoryStream.Write(readSource);
            memoryStream.Seek(0, SeekOrigin.Begin);

            using MemoryStream memoryStream2 = new();
            exchangeLimitStream.CopyTo(memoryStream2);
            Assert.AreEqual((long)exchangeLimitStream.MaxBytesRead, memoryStream2.Length);
        }

        [TestMethod]
        public void Test_WriteOverQuota_Throws()
        {
            using MemoryStream memoryStream = new();
            ExchangeLimitStream exchangeLimitStream = new(memoryStream);
            exchangeLimitStream.MaxBytesWrite = 100;

            byte[] buffer = new byte[200];
            Assert.ThrowsException<InvalidOperationException>(() => exchangeLimitStream.Write(buffer));
            Assert.AreEqual(0, memoryStream.Length);
        }

        [TestMethod]
        public async Task TestAsync()
        {
            using MemoryStream memoryStream = new();
            ExchangeLimitStream exchangeLimitStream = new(memoryStream);
            exchangeLimitStream.MaxBytesRead = 100;
            exchangeLimitStream.MaxBytesWrite = 100;


            byte[] buffer = new byte[(int)exchangeLimitStream.MaxBytesWrite];
            Random.Shared.NextBytes(buffer);


            await exchangeLimitStream.WriteAsync(buffer);
            Assert.AreEqual((long)exchangeLimitStream.MaxBytesWrite, memoryStream.Length);



            memoryStream.Seek(0, SeekOrigin.Begin);
            byte[] readSource = new byte[Random.Shared.Next(200, 400)];
            Random.Shared.NextBytes(readSource);
            await memoryStream.WriteAsync(readSource);
            memoryStream.Seek(0, SeekOrigin.Begin);

            using MemoryStream memoryStream2 = new();
            await exchangeLimitStream.CopyToAsync(memoryStream2);
            Assert.AreEqual((long)exchangeLimitStream.MaxBytesRead, memoryStream2.Length);
        }

        [TestMethod]
        public async Task TestAsync_ByteArrayRead_CountsOnce()
        {
            byte[] source = new byte[300];
            Random.Shared.NextBytes(source);
            using MemoryStream memoryStream = new(source);
            ExchangeLimitStream exchangeLimitStream = new(memoryStream);
            exchangeLimitStream.MaxBytesRead = 100;

            byte[] buffer = new byte[30];
            int total = 0;
            while (true)
            {
                int n = await exchangeLimitStream.ReadAsync(buffer, 0, buffer.Length, CancellationToken.None);
                if (n == 0) break;
                total += n;
            }
            Assert.AreEqual(100, total);
        }

        [TestMethod]
        public async Task TestAsync_WriteOverQuota_Throws()
        {
            using MemoryStream memoryStream = new();
            ExchangeLimitStream exchangeLimitStream = new(memoryStream);
            exchangeLimitStream.MaxBytesWrite = 100;

            byte[] buffer = new byte[200];
            await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => exchangeLimitStream.WriteAsync(buffer).AsTask());
            Assert.AreEqual(0, memoryStream.Length);
        }
    }
}
