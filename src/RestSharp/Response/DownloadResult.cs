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
/// Result of a download request pairing the downloaded stream (on success) with the full <see cref="RestResponse"/>.
/// </summary>
/// <param name="Stream">The response content stream when the download succeeded; otherwise <see langword="null"/>.</param>
/// <param name="Response">The full <see cref="RestResponse"/> containing status code, headers, content headers, and error or failure body details.</param>
[PublicAPI]
public sealed record DownloadResult(Stream? Stream, RestResponse Response) {
    /// <summary>
    /// Returns <see langword="true"/> when a content stream is available and the HTTP response indicates success.
    /// </summary>
    public bool IsSuccess => Stream != null && Response.IsSuccessStatusCode;
}
