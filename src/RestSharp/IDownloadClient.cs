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
/// Companion capability interface for downloads that return both the content stream and <see cref="RestResponse"/> metadata.
/// </summary>
/// <remarks>
/// Choose <see cref="DownloadAsync"/> when you need to inspect the status code, headers (such as <c>Retry-After</c>),
/// or failure payload alongside streaming a successful response. Existing callers of
/// <see cref="IRestClient.DownloadStreamAsync"/> continue to work unchanged when only a stream is required.
/// </remarks>
public interface IDownloadClient {
    /// <summary>
    /// Downloads the response content as a stream while returning <see cref="RestResponse"/> metadata on both success and failure.
    /// </summary>
    /// <param name="request">Pre-configured request instance.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// A <see cref="DownloadResult"/> containing the stream on success and <see cref="RestResponse"/> metadata.
    /// Dispose the returned <see cref="DownloadResult"/> (or its <see cref="DownloadResult.Stream"/>) when finished reading.
    /// On non-success HTTP responses, the error payload is buffered up to the internal cap (see <see cref="DownloadResult.IsErrorBodyTruncated"/>).
    /// </returns>
    Task<DownloadResult> DownloadAsync(RestRequest request, CancellationToken cancellationToken = default);
}
