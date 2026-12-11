namespace PsvPrint.Protocol;

public sealed record DeviceIdentity(
    string DeviceId,
    string SigningPublicKey,
    string AgreementPublicKey)
{
    public static DeviceIdentity Create(string deviceId, ReadOnlySpan<byte> signingPublicKey, ReadOnlySpan<byte> agreementPublicKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentOutOfRangeException.ThrowIfZero(signingPublicKey.Length);
        ArgumentOutOfRangeException.ThrowIfZero(agreementPublicKey.Length);

        return new DeviceIdentity(
            deviceId,
            Convert.ToBase64String(signingPublicKey),
            Convert.ToBase64String(agreementPublicKey));
    }
}
