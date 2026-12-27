using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Hak.Application.Security;

/// <summary>Tài khoản riêng của dịch vụ Windows (NT SERVICE\HakErp). SID suy từ tên dịch vụ theo quy tắc của Windows, nên cấp quyền được cả khi dịch vụ chưa cài.</summary>
public static class ServiceIdentity
{
    public const string Name = "HakErp";
    public static string Sid { get; } = SidOf(Name);

    public static string SidOf(string service)
    {
        var hash = SHA1.HashData(Encoding.Unicode.GetBytes(service.ToUpperInvariant()));
        return "S-1-5-80-" + string.Join('-', Enumerable.Range(0, 5).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(hash.AsSpan(i * 4))));
    }
}
