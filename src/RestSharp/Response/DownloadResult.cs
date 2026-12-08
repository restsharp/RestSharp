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

namespace RestSharp;

/// <summary>
/// Result of a download request pairing the downloaded stream (on success) with the <see cref="RestResponse"/> metadata.
/// </summary>
/// <param name="Stream">The response content stream when the download succeeded; otherwise <see langword="null"/>.</param>
/// <param name="Response">
/// The <see cref="RestResponse"/> containing status code, headers, content headers, and error or bounded failure body details.
/// For successful streams, header collections reflect open-time response headers; on .NET 8+, <see cref="RestResponseBase.TrailingHeaders"/>
/// is populated once <see cref="Stream"/> is read to EOF.
/// </param>
[PublicAPI]
public sealed record DownloadResult(Stream? Stream, RestResponse Response) : IDisposable
#if NET
    , IAsyncDisposable
#endif
{
    internal DownloadResult(
        Stream?      stream,
        RestResponse response,
        IDisposable? responseOwner,
        bool         isErrorBodyTruncated = false
    ) : this(stream, response) {
        _responseOwner       = responseOwner;
        IsErrorBodyTruncated = isErrorBodyTruncated;
    }

    IDisposable? _responseOwner;

    /// <summary>
    /// Returns <see langword="true"/> when a content stream is available and the HTTP response indicates success.
    /// </summary>
    public bool IsSuccess => Stream != null && Response.IsSuccessStatusCode;

    /// <summary>
    /// Returns <see langword="true"/> when an unsuccessful response body exceeded the maximum buffered size and was truncated.
    /// </summary>
    public bool IsErrorBodyTruncated { get; init; }

    /// <summary>
    /// Disposes the downloaded stream and any underlying HTTP response resources associated with this result.
    /// </summary>
    public void Dispose() {
        Stream?.Dispose();
        Interlocked.Exchange(ref _responseOwner, null)?.Dispose();
    }

#if NET
    /// <summary>
    /// Asynchronously disposes the downloaded stream and any underlying HTTP response resources associated with this result.
    /// </summary>
    public async ValueTask DisposeAsync() {
        if (Stream != null) {
            await Stream.DisposeAsync().ConfigureAwait(false);
        }

        var owner = Interlocked.Exchange(ref _responseOwner, null);
        if (owner is IAsyncDisposable asyncOwner) {
            await asyncOwner.DisposeAsync().ConfigureAwait(false);
        }
        else {
            owner?.Dispose();
        }
    }
#endif
}
