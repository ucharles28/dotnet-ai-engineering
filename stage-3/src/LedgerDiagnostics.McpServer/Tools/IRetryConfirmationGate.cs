using LedgerDiagnostics.McpServer.Domain;
using McpProtocolServer = ModelContextProtocol.Server.McpServer;

namespace LedgerDiagnostics.McpServer.Tools;

public sealed record RetryConfirmationRequest(
    TransferStatusRecord Transfer,
    string IdempotencyKey,
    string Reason,
    string RequestedBy,
    bool ExplicitHumanConfirmed,
    string? ConfirmationCode);

public sealed record RetryConfirmationOutcome(
    bool Approved,
    string Status,
    string ConfirmationMethod,
    string? ApproverNote,
    string Message);

public interface IRetryConfirmationGate
{
    Task<RetryConfirmationOutcome> ConfirmAsync(
        McpProtocolServer? server,
        RetryConfirmationRequest request,
        CancellationToken cancellationToken = default);
}
