namespace TqkLibrary.Streams.ThrottlingHelpers
{
    public class ThrottlingConfigure
    {
        /// <summary>
        /// delay in miliseconds, max 1000
        /// </summary>
        public uint DelayStep { get; set; } = 0;

        /// <summary>
        /// Balanced for multi streams read/write. Maximum result per step from <see cref="CalcRead"/> and <see cref="CalcWrite"/>.
        /// Zero means no per-step cap.
        /// </summary>
        public uint Balanced { get; set; } = int.MaxValue;

        /// <summary>
        /// zero mean no limit
        /// </summary>
        public uint ReadBytesPerTime { get; set; } = 0;

        /// <summary>
        /// zero mean no limit
        /// </summary>
        public uint WriteBytesPerTime { get; set; } = 0;

        /// <summary>
        /// less or equal zero mean no limit
        /// </summary>
        public TimeSpan Time { get; set; } = TimeSpan.FromSeconds(1);


        readonly object _lock_read = new();
        DateTime _lastTimeRead = DateTime.MinValue;
        uint _readBytes = 0;
        public int CalcRead(int count)
        {
            if (count < 0) throw new InvalidOperationException($"{nameof(count)} must be greater or equal 0");
            return (int)CalcRead((uint)count);
        }
        public uint CalcRead(uint count)
        {
            if (ReadBytesPerTime <= 0 || Time <= TimeSpan.Zero || count == 0) return count;
            lock (_lock_read)
            {
                DateTime now = DateTime.UtcNow;
                if (now > _lastTimeRead.Add(Time))
                {
                    _lastTimeRead = now;
                    _readBytes = 0;
                }

                // Guard against uint underflow when ReadBytesPerTime is reduced below _readBytes at runtime.
                uint remaining = _readBytes >= ReadBytesPerTime ? 0 : ReadBytesPerTime - _readBytes;
                uint balancedLimit = Balanced == 0 ? uint.MaxValue : Balanced;
                count = Math.Min(count, Math.Min(remaining, balancedLimit));
                _readBytes += count;

                return count;
            }
        }
        public void UpdateRealRead(int caculated, int realRead)
        {
            if (caculated < 0) throw new InvalidOperationException($"{nameof(caculated)} must be greater or equal 0");
            if (realRead < 0) throw new InvalidOperationException($"{nameof(realRead)} must be greater or equal 0");
            UpdateRealRead((uint)caculated, (uint)realRead);
        }
        public void UpdateRealRead(uint caculated, uint realRead)
        {
            if (caculated < realRead) throw new InvalidOperationException(realRead + " must be less or equal " + caculated);
            uint count = caculated - realRead;
            if (count > 0)
            {
                lock (_lock_read)
                {
                    if (count >= _readBytes) _readBytes = 0;
                    else _readBytes -= count;
                }
            }
        }




        readonly object _lock_write = new();
        DateTime _lastTimeWrite = DateTime.MinValue;
        uint _writeBytes = 0;
        public int CalcWrite(int count)
        {
            if (count < 0) throw new InvalidOperationException($"{nameof(count)} must be greater or equal 0");
            return (int)CalcWrite((uint)count);
        }
        public uint CalcWrite(uint count)
        {
            if (WriteBytesPerTime <= 0 || Time <= TimeSpan.Zero || count == 0) return count;
            lock (_lock_write)
            {
                DateTime now = DateTime.UtcNow;
                if (now > _lastTimeWrite.Add(Time))
                {
                    _lastTimeWrite = now;
                    _writeBytes = 0;
                }

                // Guard against uint underflow when WriteBytesPerTime is reduced below _writeBytes at runtime.
                uint remaining = _writeBytes >= WriteBytesPerTime ? 0 : WriteBytesPerTime - _writeBytes;
                uint balancedLimit = Balanced == 0 ? uint.MaxValue : Balanced;
                count = Math.Min(count, Math.Min(remaining, balancedLimit));
                _writeBytes += count;

                return count;
            }
        }
        public void UpdateRealWrite(int caculated, int realWrite)
        {
            if (caculated < 0) throw new InvalidOperationException($"{nameof(caculated)} must be greater or equal 0");
            if (realWrite < 0) throw new InvalidOperationException($"{nameof(realWrite)} must be greater or equal 0");
            UpdateRealWrite((uint)caculated, (uint)realWrite);
        }
        public void UpdateRealWrite(uint caculated, uint realWrite)
        {
            if (caculated < realWrite) throw new InvalidOperationException(realWrite + " must be less or equal " + caculated);
            uint count = caculated - realWrite;
            if (count > 0)
            {
                lock (_lock_write)
                {
                    if (count >= _writeBytes) _writeBytes = 0;
                    else _writeBytes -= count;
                }
            }
        }
    }
}
