using System.Security.Cryptography;
using System.Text;

namespace Domec.DPS.Runtime.Commands;

internal static class CommandPayloadHasher
{
    public static string Hash(string payloadJson)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(payloadJson));
        return Convert.ToHexString(bytes);
    }
}
