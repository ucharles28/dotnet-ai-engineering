using System.Text.Json;
using ModelContextProtocol.Protocol;
using McpProtocolServer = ModelContextProtocol.Server.McpServer;

namespace LedgerDiagnostics.McpServer.Tools;

public sealed class McpRetryConfirmationGate : IRetryConfirmationGate
{
    public const string ApprovedStatus = "Approved";
    public const string DeclinedStatus = "Declined";
    public const string ConfirmationRequiredStatus = "ConfirmationRequired";

    public const string ElicitationMethod = "McpElicitation";
    public const string ExplicitCodeMethod = "ExplicitConfirmationCode";

    public static string ExpectedConfirmationCode(string transferId) =>
        $"CONFIRM-{transferId.Trim().ToUpperInvariant()}";

    public async Task<RetryConfirmationOutcome> ConfirmAsync(
        McpProtocolServer? server,
        RetryConfirmationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (server?.ClientCapabilities?.Elicitation is not null)
        {
            var transfer = request.Transfer;
            var elicitParams = new ElicitRequestParams
            {
                Message =
                    $"Confirm flagging transfer {transfer.TransferId} ({transfer.Amount:N2} {transfer.Currency}, " +
                    $"channel {transfer.Channel}, state {transfer.LedgerStatus}/{transfer.SettlementStatus}, " +
                    $"failure {transfer.FailureCode ?? "NONE"}) for idempotent retry.\n" +
                    $"Requested by: {request.RequestedBy}\nReason: {request.Reason}",
                RequestedSchema = new ElicitRequestParams.RequestSchema
                {
                    Properties =
                    {
                        ["approve"] = new ElicitRequestParams.BooleanSchema
                        {
                            Title = "Approve Retry Flag",
                            Description = "Set to true only after verifying no double-debit or settlement conflict exists.",
                            Default = false
                        },
                        ["approverNote"] = new ElicitRequestParams.StringSchema
                        {
                            Title = "Approver Note (Optional)",
                            Description = "Optional audit note recorded with the retry ticket.",
                            MaxLength = 200
                        }
                    },
                    Required = ["approve"]
                }
            };

            var result = await server.ElicitAsync(elicitParams, cancellationToken);
            var approved = result.IsAccepted &&
                           result.Content is not null &&
                           result.Content.TryGetValue("approve", out var approveEl) &&
                           approveEl.ValueKind == JsonValueKind.True;

            string? approverNote = null;
            if (result.Content is not null &&
                result.Content.TryGetValue("approverNote", out var noteEl) &&
                noteEl.ValueKind == JsonValueKind.String)
            {
                approverNote = noteEl.GetString();
            }

            return approved
                ? new RetryConfirmationOutcome(
                    Approved: true,
                    Status: ApprovedStatus,
                    ConfirmationMethod: ElicitationMethod,
                    ApproverNote: approverNote,
                    Message: "Operator approved retry flag via MCP Elicitation.")
                : new RetryConfirmationOutcome(
                    Approved: false,
                    Status: DeclinedStatus,
                    ConfirmationMethod: ElicitationMethod,
                    ApproverNote: approverNote,
                    Message: "Operator declined or cancelled the retry flag via MCP Elicitation. No state was modified.");
        }

        var expectedCode = ExpectedConfirmationCode(request.Transfer.TransferId);
        if (request.ExplicitHumanConfirmed &&
            string.Equals(request.ConfirmationCode?.Trim(), expectedCode, StringComparison.OrdinalIgnoreCase))
        {
            return new RetryConfirmationOutcome(
                Approved: true,
                Status: ApprovedStatus,
                ConfirmationMethod: ExplicitCodeMethod,
                ApproverNote: $"Confirmed via fallback code {expectedCode}.",
                Message: "Retry flag approved via explicit human confirmation code.");
        }

        return new RetryConfirmationOutcome(
            Approved: false,
            Status: ConfirmationRequiredStatus,
            ConfirmationMethod: "None",
            ApproverNote: null,
            Message:
                $"Human confirmation required before flagging '{request.Transfer.TransferId}' for retry. " +
                $"Use an MCP Elicitation-capable client, or after obtaining explicit operator approval re-submit with " +
                $"explicitHumanConfirmed=true and confirmationCode='{expectedCode}'.");
    }
}
