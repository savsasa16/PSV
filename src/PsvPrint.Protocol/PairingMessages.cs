namespace PsvPrint.Protocol;

public sealed record PairingRequest(string Code, DeviceIdentity Client);
public sealed record ConnectionRequest(DeviceIdentity Client, string DeviceName);

public sealed record PairingResponse(
    bool Success,
    string? Error,
    string HostId,
    string? PairToken,
    string HostAgreementPublicKey,
    string HostName);

public sealed record HostInformation(
    string HostId,
    string HostName,
    string AgreementPublicKey,
    string CertificateThumbprint);
