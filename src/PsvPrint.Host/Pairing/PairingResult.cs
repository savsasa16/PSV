using PsvPrint.Protocol;

namespace PsvPrint.Host.Pairing;

public enum PairingOutcome
{
    Paired,
    InvalidCode,
    ExpiredCode,
    AlreadyPaired
}

public sealed record PairedClient(DeviceIdentity Identity, string RelayPairToken, DateTimeOffset PairedAt);

public sealed record PairingResult(PairingOutcome Outcome, PairedClient? Client = null);
