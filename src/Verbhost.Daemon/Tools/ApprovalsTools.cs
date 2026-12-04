using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Verbhost.Daemon.Audit;
using Verbhost.Daemon.Store;

namespace Verbhost.Daemon.Tools;

/// <summary>approvals_status — how an agent learns what Brauk decided.
/// Polling is also the trigger: the first poll that finds a request
/// approved executes it exactly once and returns the outcome; later
/// polls return the recorded outcome. Agents see only their own
/// approvals. Nothing here ever blocks or expires by default.</summary>
[McpServerToolType]
public sealed class ApprovalsTools(
    IHttpContextAccessor http, AuditLog audit,
    ApprovalStore approvals, ConfigStore store)
    : ToolBase(http, audit)
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [McpServerTool(Name = "approvals_status")]
    [Description("Check one of your approval requests by id. Returns pending, " +
                 "denied, or — once approved — executes the action and returns " +
                 "its result (executed / failed).")]
    public Task<string> ApprovalsStatus(
        [Description("The approval id a gated verb returned.")] string approvalId) => Run(
        "approvals.status", "gated", "approvals.status",
        async () =>
        {
            var record = approvals.Get(approvalId);
            if (record is null || record.Agent != Agent.Id)
                throw new McpException($"No approval '{approvalId}' for this identity.");

            switch (record.Status)
            {
                case "pending":
                    return JsonSerializer.Serialize(new
                    {
                        status = "pending",
                        approvalId = record.Id,
                        verb = record.Verb,
                        summary = record.ArgsSummary,
                    }, Indented);

                case "denied":
                    return JsonSerializer.Serialize(new
                    {
                        status = "denied",
                        approvalId = record.Id,
                        verb = record.Verb,
                        summary = record.ArgsSummary,
                        decidedUtc = record.DecidedUtc,
                    }, Indented);

                case "executed":
                    return JsonSerializer.Serialize(new
                    {
                        status = "executed",
                        approvalId = record.Id,
                        verb = record.Verb,
                        result = record.Outcome,
                    }, Indented);

                case "failed":
                    return JsonSerializer.Serialize(new
                    {
                        status = "failed",
                        approvalId = record.Id,
                        verb = record.Verb,
                        error = record.Outcome,
                    }, Indented);

                case "approved":
                    try
                    {
                        var outcome = await GatedExecutor.ExecuteAsync(
                            store.Current, Agent, record);
                        approvals.MarkExecuted(record.Id, outcome);
                        return JsonSerializer.Serialize(new
                        {
                            status = "executed",
                            approvalId = record.Id,
                            verb = record.Verb,
                            result = outcome,
                        }, Indented);
                    }
                    catch (Exception ex)
                    {
                        approvals.MarkFailed(record.Id, ex.Message);
                        return JsonSerializer.Serialize(new
                        {
                            status = "failed",
                            approvalId = record.Id,
                            verb = record.Verb,
                            error = ex.Message,
                        }, Indented);
                    }

                default:
                    throw new McpException($"Approval '{approvalId}' is in an unknown state.");
            }
        },
        result => $"status={JsonField(result, "status")}");
}
