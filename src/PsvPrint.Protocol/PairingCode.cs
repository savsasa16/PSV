using System.Security.Cryptography;

namespace PsvPrint.Protocol;

public sealed record PairingCode(string Value, DateTimeOffset ExpiresAt)
{
    public static PairingCode Create(DateTimeOffset now)
    {
        var value = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        return new PairingCode(value, now.AddMinutes(ProtocolConstants.PairingCodeLifetimeMinutes));
    }

    public bool IsValidAt(DateTimeOffset now) => now < ExpiresAt;
}
