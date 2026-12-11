using System.Printing;

namespace PsvPrint.Host.Printing;

public sealed record PrinterOption(string Name, bool IsDefault, PrintQueueStatus Status);
