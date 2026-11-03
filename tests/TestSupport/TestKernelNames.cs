namespace Marquee.Tests.TestSupport;

internal sealed class TestKernelNames
{
    static readonly string RunId = Guid.NewGuid().ToString("N");
    readonly string _scopeId = Guid.NewGuid().ToString("N");

    public string Id(string purpose) => $"Marquee.Tests.{RunId}.{_scopeId}.{purpose}";
    public string Local(string purpose) => $@"Local\{Id(purpose)}";
    public string InSession(int sessionId, string purpose) =>
        $@"Session\{sessionId}\{Id(purpose)}";
}
