using System.Security.Cryptography;
using System.Text;

namespace Proxy.Utils
{
    public static class HashUtils
    {
        public static string ComputeMd5(string input)
        {
            using var md5 = MD5.Create();
            var hash = md5.ComputeHash(Encoding.UTF8.GetBytes(input));
            return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
        }
    }
}
