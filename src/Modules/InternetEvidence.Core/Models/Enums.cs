namespace InternetEvidence.Core.Models;

// Serialized as snake_case_lower strings (see JsonDefaults). Names must match docs/DATA-MODEL.md.

public enum TargetKind { Gateway, Icmp, Dns }

public enum TargetRole { Local, Internet }

public enum ProbeError
{
    Timeout,
    Unreachable,
    TtlExpired,
    NoNetwork,
    ResolveFailed,
    DnsError,
    BadResponse,
    SendFailed,
}

public enum ConnectionState
{
    Online,
    Degraded,
    DnsDown,
    InternetDown,
    LocalDown,
    NoNetwork,
    Unknown,
}

public enum GatewayStatus { Ok, Fail, Unknown }

public enum OutageKind { Internet, Local, NoNetwork }

public enum GapReason { Sleep, Paused, AppNotRunning, Stall }

public enum Theme { System, Light, Dark }

public enum Language { System, En, Tr }

public static class ConnectionStates
{
    /// <summary>States that are outage candidates (MEASUREMENT-METHOD §4).</summary>
    public static bool IsDown(this ConnectionState state) =>
        state is ConnectionState.NoNetwork or ConnectionState.LocalDown or ConnectionState.InternetDown;
}
