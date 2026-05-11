using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using SynzPhantom.Core.Persistence.Entities;

namespace SynzPhantom.Core.Alerts;

/// <summary>
/// Sends threat alerts to a Discord webhook using rich embeds.
/// </summary>
public class DiscordAlertChannel : IAlertChannel
{
    public string ChannelType => "Discord";
    private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public async Task<AlertDeliveryResult> SendAsync(AlertPayload payload, AlertRuleEntity rule)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var embed = new
            {
                embeds = new[]
                {
                    new
                    {
                        title = $"🚨 Phantom Alert — {payload.Event.ThreatLevel}",
                        description = payload.Summary,
                        color = payload.EmbedColor,
                        fields = new[]
                        {
                            new { name = "Source IP", value = payload.Event.SourceIP, inline = true },
                            new { name = "Dest Port", value = payload.Event.DestPort.ToString(), inline = true },
                            new { name = "Score", value = $"{payload.Event.AnomalyScore:P1}", inline = true },
                            new { name = "Sensor", value = payload.SensorName, inline = true },
                            new { name = "Blocked", value = payload.Event.IsBlocked ? "✅ Yes" : "❌ No", inline = true },
                            new { name = "Active Slots", value = string.Join(", ", payload.ActiveSlots), inline = false },
                        },
                        footer = new { text = $"Tenant: {payload.TenantName} | {payload.Event.Timestamp:u}" },
                    }
                }
            };

            var response = await _http.PostAsJsonAsync(rule.Endpoint, embed);
            sw.Stop();

            return response.IsSuccessStatusCode
                ? new AlertDeliveryResult(true, LatencyMs: sw.Elapsed.TotalMilliseconds)
                : new AlertDeliveryResult(false, $"Discord returned {response.StatusCode}", sw.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new AlertDeliveryResult(false, ex.Message, sw.Elapsed.TotalMilliseconds);
        }
    }
}

/// <summary>
/// Sends threat alerts via generic HTTP webhook with HMAC signature.
/// Compatible with PagerDuty, Opsgenie, ServiceNow, and any SOAR platform.
/// </summary>
public class WebhookAlertChannel : IAlertChannel
{
    public string ChannelType => "Webhook";
    private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public async Task<AlertDeliveryResult> SendAsync(AlertPayload payload, AlertRuleEntity rule)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var body = new
            {
                event_type = "phantom.threat_detected",
                tenant_id = payload.TenantId,
                tenant_name = payload.TenantName,
                threat_level = payload.Event.ThreatLevel.ToString(),
                anomaly_score = payload.Event.AnomalyScore,
                source_ip = payload.Event.SourceIP,
                dest_port = payload.Event.DestPort,
                is_blocked = payload.Event.IsBlocked,
                active_slots = payload.ActiveSlots,
                sensor_name = payload.SensorName,
                timestamp = payload.Event.Timestamp.ToString("o"),
                event_id = payload.Event.Id,
            };

            var json = JsonSerializer.Serialize(body);
            var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

            // Add HMAC signature header if secret is configured
            if (!string.IsNullOrEmpty(rule.WebhookSecret))
            {
                var hmac = new System.Security.Cryptography.HMACSHA256(
                    System.Text.Encoding.UTF8.GetBytes(rule.WebhookSecret));
                var sig = Convert.ToHexStringLower(hmac.ComputeHash(System.Text.Encoding.UTF8.GetBytes(json)));
                content.Headers.Add("X-Phantom-Signature", $"sha256={sig}");
            }

            var response = await _http.PostAsync(rule.Endpoint, content);
            sw.Stop();

            return response.IsSuccessStatusCode
                ? new AlertDeliveryResult(true, LatencyMs: sw.Elapsed.TotalMilliseconds)
                : new AlertDeliveryResult(false, $"Webhook returned {response.StatusCode}", sw.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new AlertDeliveryResult(false, ex.Message, sw.Elapsed.TotalMilliseconds);
        }
    }
}

/// <summary>
/// Sends threat alerts in CEF (Common Event Format) over UDP to a syslog server.
/// Compatible with Splunk, Microsoft Sentinel, IBM QRadar, Elastic SIEM.
/// </summary>
public class SyslogAlertChannel : IAlertChannel
{
    public string ChannelType => "Syslog";

    public async Task<AlertDeliveryResult> SendAsync(AlertPayload payload, AlertRuleEntity rule)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            // Parse endpoint as host:port (e.g. "syslog.example.com:514")
            var parts = rule.Endpoint.Split(':');
            var host = parts[0];
            var port = parts.Length > 1 ? int.Parse(parts[1]) : 514;

            // Build CEF format message
            // CEF:Version|Device Vendor|Device Product|Device Version|Signature ID|Name|Severity|Extension
            var severity = payload.Event.ThreatLevel switch
            {
                Models.ThreatLevel.Critical => 10,
                Models.ThreatLevel.High => 7,
                Models.ThreatLevel.Medium => 5,
                Models.ThreatLevel.Low => 3,
                _ => 1,
            };

            var cef = $"CEF:0|SynzLabs|Phantom|1.0|{payload.Event.ThreatLevel}|" +
                      $"Threat Detected|{severity}|" +
                      $"src={payload.Event.SourceIP} " +
                      $"dpt={payload.Event.DestPort} " +
                      $"cs1={payload.Event.AnomalyScore:F4} cs1Label=AnomalyScore " +
                      $"cs2={string.Join(";", payload.ActiveSlots)} cs2Label=ActiveSlots " +
                      $"cs3={payload.SensorName} cs3Label=SensorName " +
                      $"act={(payload.Event.IsBlocked ? "Block" : "Allow")} " +
                      $"rt={payload.Event.Timestamp:o}";

            // RFC 5424 syslog header + CEF payload
            var facility = 10; // security/authorization
            var priority = facility * 8 + (severity > 5 ? 2 : 6); // err or info
            var syslogMessage = $"<{priority}>1 {DateTime.UtcNow:o} phantom-console SynzPhantom - - - {cef}";

            using var udpClient = new System.Net.Sockets.UdpClient();
            var data = System.Text.Encoding.UTF8.GetBytes(syslogMessage);
            await udpClient.SendAsync(data, data.Length, host, port);
            sw.Stop();

            return new AlertDeliveryResult(true, LatencyMs: sw.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new AlertDeliveryResult(false, ex.Message, sw.Elapsed.TotalMilliseconds);
        }
    }
}

/// <summary>
/// Sends threat alerts via SMTP email with HTML body.
/// </summary>
public class EmailAlertChannel : IAlertChannel
{
    public string ChannelType => "Email";

    public async Task<AlertDeliveryResult> SendAsync(AlertPayload payload, AlertRuleEntity rule)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            // Endpoint format: "smtp://host:port?user=xxx&pass=yyy&from=alert@synz.io"
            // For simplicity, using endpoint as direct email address and
            // SMTP config from environment variables
            var smtpHost = Environment.GetEnvironmentVariable("PHANTOM_SMTP_HOST") ?? "localhost";
            var smtpPort = int.Parse(Environment.GetEnvironmentVariable("PHANTOM_SMTP_PORT") ?? "587");

            using var client = new System.Net.Mail.SmtpClient(smtpHost, smtpPort)
            {
                EnableSsl = true,
                DeliveryMethod = System.Net.Mail.SmtpDeliveryMethod.Network,
            };

            var smtpUser = Environment.GetEnvironmentVariable("PHANTOM_SMTP_USER");
            if (smtpUser != null)
            {
                client.Credentials = new System.Net.NetworkCredential(
                    smtpUser,
                    Environment.GetEnvironmentVariable("PHANTOM_SMTP_PASS"));
            }

            var from = Environment.GetEnvironmentVariable("PHANTOM_SMTP_FROM") ?? "alert@synzlabs.io";

            var htmlBody = $"""
                <div style="font-family:Inter,sans-serif;background:#0a0e1a;color:#e0e0e0;padding:24px;border-radius:8px">
                    <h2 style="color:#00d4ff;margin:0">🚨 Phantom Alert — {payload.Event.ThreatLevel}</h2>
                    <hr style="border-color:#1a2040">
                    <table style="width:100%;color:#c0c0c0">
                        <tr><td><b>Source IP</b></td><td>{payload.Event.SourceIP}</td></tr>
                        <tr><td><b>Dest Port</b></td><td>{payload.Event.DestPort}</td></tr>
                        <tr><td><b>Score</b></td><td>{payload.Event.AnomalyScore:P1}</td></tr>
                        <tr><td><b>Sensor</b></td><td>{payload.SensorName}</td></tr>
                        <tr><td><b>Active Slots</b></td><td>{string.Join(", ", payload.ActiveSlots)}</td></tr>
                        <tr><td><b>Blocked</b></td><td>{(payload.Event.IsBlocked ? "Yes" : "No")}</td></tr>
                    </table>
                    <p style="color:#666;margin-top:16px;font-size:12px">
                        Tenant: {payload.TenantName} | {payload.Event.Timestamp:u}
                    </p>
                </div>
                """;

            var msg = new System.Net.Mail.MailMessage(from, rule.Endpoint)
            {
                Subject = $"[Phantom] {payload.Event.ThreatLevel} — {payload.Event.SourceIP}",
                Body = htmlBody,
                IsBodyHtml = true,
            };

            await client.SendMailAsync(msg);
            sw.Stop();
            return new AlertDeliveryResult(true, LatencyMs: sw.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new AlertDeliveryResult(false, ex.Message, sw.Elapsed.TotalMilliseconds);
        }
    }
}
