// Compiled only by scripts/package-smoke.sh (-p:Sl4nReservedCanary=true), which expects the build
// to FAIL with SL4N001: proof that the analyzer ships in the sl4n package and fires in a consumer.
using Microsoft.Extensions.Logging;

internal static class ReservedCanary
{
    internal static void Charge(ILogger logger) => logger.LogInformation("charged {level}", "gold");
}
