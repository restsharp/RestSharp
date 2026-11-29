
using System.Security.Cryptography;

namespace RestSharp;

internal static class SecurityGateDemo {
    internal static byte[] Sign(byte[] data) {
        var hmac = new HMACSHA256();
        return hmac.ComputeHash(data);
    }
}
