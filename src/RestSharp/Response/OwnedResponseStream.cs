//  Copyright (c) .NET Foundation and Contributors
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
// http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using RestSharp.Extensions;

namespace RestSharp;

sealed class OwnedResponseStream(
    Stream               inner,
    IDisposable          owner,
    HttpResponseMessage? httpResponse = null,
    RestResponse?        response     = null
) : Stream {
    readonly Stream               _inner        = inner;
    readonly HttpResponseMessage? _httpResponse = httpResponse;
    readonly RestResponse?        _response     = response;
    IDisposable?                  _owner        = owner;
    int                           _disposed;
    int                           _trailersCaptured;

    public override bool CanRead => _inner.CanRead;
    public override bool CanSeek => _inner.CanSeek;
    public override bool CanWrite => _inner.CanWrite;
    public override bool CanTimeout => _inner.CanTimeout;
    public override long Length => _inner.Length;

    public override long Position {
        get => _inner.Position;
        set => _inner.Position = value;
    }

    public override int ReadTimeout {
        get => _inner.ReadTimeout;
        set => _inner.ReadTimeout = value;
    }

    public override int WriteTimeout {
        get => _inner.WriteTimeout;
        set => _inner.WriteTimeout = value;
    }

    public override void Flush() => _inner.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);

    public override int Read(byte[] buffer, int offset, int count) {
        var read = _inner.Read(buffer, offset, count);
        if (read == 0) TryPopulateTrailers();
        return read;
    }

#if NET
    public override int Read(Span<byte> buffer) {
        var read = _inner.Read(buffer);
        if (read == 0) TryPopulateTrailers();
        return read;
    }
#endif

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) {
        var read = await _inner.ReadAsync(buffer, offset, count, cancellationToken).ConfigureAwait(false);
        if (read == 0) TryPopulateTrailers();
        return read;
    }

#if NET
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) {
        var read = await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (read == 0) TryPopulateTrailers();
        return read;
    }
#endif

    public override int ReadByte() {
        var value = _inner.ReadByte();
        if (value == -1) TryPopulateTrailers();
        return value;
    }

    public override IAsyncResult BeginRead(byte[] buffer, int offset, int count, AsyncCallback? callback, object? state)
        => _inner.BeginRead(buffer, offset, count, callback, state);

    public override int EndRead(IAsyncResult asyncResult) {
        var read = _inner.EndRead(asyncResult);
        if (read == 0) TryPopulateTrailers();
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);

    public override void SetLength(long value) => _inner.SetLength(value);

    public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);

#if NET
    public override void Write(ReadOnlySpan<byte> buffer) => _inner.Write(buffer);
#endif

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => _inner.WriteAsync(buffer, offset, count, cancellationToken);

#if NET
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        => _inner.WriteAsync(buffer, cancellationToken);
#endif

    public override void WriteByte(byte value) => _inner.WriteByte(value);

    public override IAsyncResult BeginWrite(byte[] buffer, int offset, int count, AsyncCallback? callback, object? state)
        => _inner.BeginWrite(buffer, offset, count, callback, state);

    public override void EndWrite(IAsyncResult asyncResult) => _inner.EndWrite(asyncResult);

    public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) {
        await _inner.CopyToAsync(destination, bufferSize, cancellationToken).ConfigureAwait(false);
        TryPopulateTrailers();
    }

#if NET
    public override void CopyTo(Stream destination, int bufferSize) {
        _inner.CopyTo(destination, bufferSize);
        TryPopulateTrailers();
    }

    public override async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) == 0) {
            await _inner.DisposeAsync().ConfigureAwait(false);
            var disposableOwner = Interlocked.Exchange(ref _owner, null);
            if (disposableOwner is IAsyncDisposable asyncOwner) {
                await asyncOwner.DisposeAsync().ConfigureAwait(false);
            }
            else {
                disposableOwner?.Dispose();
            }
        }

        await base.DisposeAsync().ConfigureAwait(false);
    }
#endif

    protected override void Dispose(bool disposing) {
        if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0) {
            _inner.Dispose();
            Interlocked.Exchange(ref _owner, null)?.Dispose();
        }

        base.Dispose(disposing);
    }

    void TryPopulateTrailers() {
#if NET
        if (_response == null || _httpResponse == null || Volatile.Read(ref _disposed) != 0) return;

        if (Interlocked.Exchange(ref _trailersCaptured, 1) == 0) {
            _response.TrailingHeaders = _httpResponse.TrailingHeaders.GetHeaderParameters();
        }
#endif
    }
}
