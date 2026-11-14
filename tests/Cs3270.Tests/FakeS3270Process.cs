using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Cs3270.Tests
{
    /// <summary>An in-memory stand-in for s3270: records commands and replays canned replies.</summary>
    internal sealed class FakeS3270Process : IS3270Process
    {
        private readonly MemoryStream _stdin = new MemoryStream();
        private readonly FeedStream _stdout;

        /// <param name="blockWhenEmpty">
        /// When true, reads wait for <see cref="Reply(byte[])"/> instead of reporting end of stream, and async
        /// reads ignore their cancellation token (like synchronous pipe handles on Windows).
        /// </param>
        public FakeS3270Process(bool blockWhenEmpty = false)
        {
            _stdout = new FeedStream(blockWhenEmpty);
        }

        public IReadOnlyList<string>? StartArgs { get; private set; }
        public bool Disposed { get; private set; }

        public Stream StandardInput => _stdin;
        public Stream StandardOutput => _stdout;

        public IS3270Process Start(IReadOnlyList<string> args)
        {
            StartArgs = args;
            return this;
        }

        /// <summary>Queues bytes for s3270's stdout.</summary>
        public void Reply(byte[] bytes) => _stdout.Feed(bytes);

        public void Reply(string text) => Reply(Encoding.Latin1.GetBytes(text));

        /// <summary>Everything written to stdin so far.</summary>
        public byte[] Written
        {
            get { lock (_stdin) return _stdin.ToArray(); }
        }

        public string WrittenText => Encoding.Latin1.GetString(Written);

        public void ClearWritten()
        {
            lock (_stdin) _stdin.SetLength(0);
        }

        public void Dispose()
        {
            Disposed = true;
            _stdout.Close();
        }

        private sealed class FeedStream : Stream
        {
            private readonly Queue<byte> _bytes = new Queue<byte>();
            private readonly SemaphoreSlim _available = new SemaphoreSlim(0);
            private readonly bool _blockWhenEmpty;
            private bool _closed;

            public FeedStream(bool blockWhenEmpty) => _blockWhenEmpty = blockWhenEmpty;

            public void Feed(byte[] bytes)
            {
                lock (_bytes)
                {
                    foreach (var b in bytes) _bytes.Enqueue(b);
                }

                _available.Release();
            }

            public override void Close()
            {
                _closed = true;
                _available.Release();
                base.Close();
            }

            private int Take(byte[] buffer, int offset, int count)
            {
                lock (_bytes)
                {
                    var n = 0;
                    while (n < count && _bytes.Count > 0) buffer[offset + n++] = _bytes.Dequeue();
                    return n;
                }
            }

            private bool IsEmpty
            {
                get { lock (_bytes) return _bytes.Count == 0; }
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                while (_blockWhenEmpty && IsEmpty && !_closed) _available.Wait();
                return Take(buffer, offset, count);
            }

            public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                // Deliberately ignores cancellationToken.
                while (_blockWhenEmpty && IsEmpty && !_closed) await _available.WaitAsync().ConfigureAwait(false);
                return Take(buffer, offset, count);
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
