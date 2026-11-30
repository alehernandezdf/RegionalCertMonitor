// BEGIN-FEAT::BE-665::2026-03-17::AHL::Servicio de notificación por email via SMTP (AWS SES SMTP)
using System.Net;
using System.Net.Mail;
using Monitoreo.Worker.Models;

namespace Monitoreo.Worker.Services.Notification;

public class EmailNotificationService : INotificationService
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<EmailNotificationService> _logger;

    public EmailNotificationService(
        IConfiguration configuration,
        ILogger<EmailNotificationService> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    public async Task NotifyAsync(NotificationPayload payload, CancellationToken ct)
    {
        if (payload.Type != NotificationType.Email || payload.Recipients.Count == 0)
            return;

        var smtpServer = _configuration["Email:SmtpServer"];
        var smtpPort = _configuration.GetValue("Email:Port", 587);
        var smtpUser = _configuration["Email:Username"];
        var smtpPass = _configuration["Email:Password"];
        var fromAddress = _configuration["Email:FromAddress"] ?? "eface@digifact.com.gt";
        var fromName = _configuration["Email:FromName"] ?? "MONITOREO FEL DIGIFACT";

        if (string.IsNullOrWhiteSpace(smtpServer) || string.IsNullOrWhiteSpace(smtpUser) || string.IsNullOrWhiteSpace(smtpPass))
        {
            _logger.LogWarning("Email NO enviado: configuracion SMTP incompleta (Email:SmtpServer/Username/Password)");
            return;
        }

        var result = payload.Result;
        var apiLabel = ApiLabel(result.CertificationType);
        var countryName = CountryName(result.Country);

        string subject, body;
        if (payload.SlowAlert is { } slow)
        {
            // FEAT::BE-672::2026-11-29::AHL::Alerta de LENTITUD: asunto con la sonda y el tiempo mas alto; cuerpo naranja (no rojo) para distinguirla de la caida
            subject = $"⚠️ LENTITUD {countryName}: {apiLabel} hasta {slow.MaxMs / 1000.0:0.0} s";
            body = BuildSlowHtmlBody(result, slow, apiLabel, countryName, subject);
        }
        else
        {
            var tituloAccion = result.ResultStatus ? "DEMORA EN CERTIFICACION" : "ERROR EN CERTIFICACION";
            subject = $"🚨 ALERTA {countryName}: {tituloAccion} {apiLabel}";
            body = BuildHtmlBody(result, apiLabel, countryName, subject);
        }

        using var msg = new MailMessage();
        msg.From = new MailAddress(fromAddress, fromName);
        foreach (var recipient in payload.Recipients)
            msg.To.Add(recipient);
        msg.Subject = subject;
        msg.Body = body;
        msg.IsBodyHtml = true;
        // FIX::BE-672::2026-09-21::AHL::Alertas de FALLO como correo de PRIORIDAD ALTA (bandera roja en Outlook/Gmail).
        // Las de lentitud van con prioridad normal: son aviso, no incidente.
        if (payload.SlowAlert is null)
        {
            msg.Priority = MailPriority.High;
            msg.Headers.Add("Importance", "High");
            msg.Headers.Add("X-MSMail-Priority", "High");
        }

        using var smtp = new SmtpClient(smtpServer, smtpPort)
        {
            EnableSsl = true,
            Credentials = new NetworkCredential(smtpUser, smtpPass)
        };

        await smtp.SendMailAsync(msg, ct);
        _logger.LogInformation("Email enviado a {Count} destinatarios para {Country}/{CertType}",
            payload.Recipients.Count, result.Country, result.CertificationType);
    }

    private static string BuildHtmlBody(MonitoringResult result, string apiLabel, string countryName, string titulo)
    {
        // Respuesta completa del servicio (sin truncar). Si no hay, usa el mensaje de error.
        var respuesta = result.RawResponse;
        if (string.IsNullOrWhiteSpace(respuesta))
            respuesta = result.EventErrorMessage ?? "Sin respuesta del servicio";

        var respuestaHtml = System.Net.WebUtility.HtmlEncode(respuesta);

        return $"""
            <html><body style='font-family:Arial,sans-serif;'>
            <table width='900' bgcolor='#f2f2f2' style='border-collapse:collapse;'>
              <tr><td align='center' bgcolor='#D13438' style='color:white;padding:12px;font-size:16px;'><b>{titulo}</b></td></tr>
              <tr><td style='padding:15px;'>
                <table width='100%' style='border-collapse:collapse;'>
                  <tr><td style='padding:6px;width:160px;'><b>API:</b></td><td style='padding:6px;'>{apiLabel}</td></tr>
                  <tr><td style='padding:6px;'><b>País:</b></td><td style='padding:6px;'>{countryName} ({result.Country})</td></tr>
                  <tr><td style='padding:6px;'><b>Estado:</b></td><td style='padding:6px;'>{(result.ResultStatus ? "Exitoso (demora)" : "Fallido")}</td></tr>
                  <tr><td style='padding:6px;'><b>Tiempo:</b></td><td style='padding:6px;'>{result.TransactionTimeMs} ms ({Math.Round(result.TransactionTimeMs / 1000.0, 2)} s)</td></tr>
                  <tr><td style='padding:6px;'><b>Endpoint:</b></td><td style='padding:6px;word-break:break-all;'>{result.Endpoint}</td></tr>
                  <tr><td style='padding:6px;'><b>Fecha:</b></td><td style='padding:6px;'>{result.CreatedAt:yyyy-MM-dd HH:mm:ss zzz}</td></tr>
                </table>
              </td></tr>
              <tr><td align='center' bgcolor='#D13438' style='color:white;padding:8px;font-size:14px;'><b>RESPUESTA COMPLETA DEL SERVICIO</b></td></tr>
              <tr><td style='padding:15px;'>
                <pre style='white-space:pre-wrap;word-break:break-word;color:#000000;font-size:12px;margin:0;'>{respuestaHtml}</pre>
              </td></tr>
            </table>
            </body></html>
            """;
    }

    // BEGIN-FEAT::BE-672::2026-11-29::AHL::Cuerpo de la alerta de LENTITUD: resumen + tabla con cada tiempo alto de la ventana
    private static string BuildSlowHtmlBody(MonitoringResult result, SlowResponseAlert slow, string apiLabel, string countryName, string titulo)
    {
        var filas = string.Join("", slow.Samples.OrderBy(s => s.At).Select(s =>
            $"<tr><td style='padding:6px;border-bottom:1px solid #ddd;'>{s.At:yyyy-MM-dd HH:mm:ss zzz}</td>" +
            $"<td style='padding:6px;border-bottom:1px solid #ddd;text-align:right;'><b>{s.TransactionTimeMs / 1000.0:0.0} s</b> ({s.TransactionTimeMs} ms)</td></tr>"));

        var resumen = $"Se registraron <b>{slow.Samples.Count}</b> certificaciones de más de <b>{slow.ThresholdMs / 1000.0:0.#} s</b> " +
                      $"en los últimos <b>{slow.WindowMinutes} min</b> ({slow.FirstAt:HH:mm} a {slow.LastAt:HH:mm}). " +
                      $"Tiempo más alto: <b>{slow.MaxMs / 1000.0:0.0} s</b>. Todas respondieron correctamente: no es una caída, es lentitud.";

        return $"""
            <html><body style='font-family:Arial,sans-serif;'>
            <table width='900' bgcolor='#f2f2f2' style='border-collapse:collapse;'>
              <tr><td align='center' bgcolor='#F7630C' style='color:white;padding:12px;font-size:16px;'><b>{titulo}</b></td></tr>
              <tr><td style='padding:15px;font-size:14px;'>{resumen}</td></tr>
              <tr><td style='padding:0 15px 15px 15px;'>
                <table width='100%' style='border-collapse:collapse;'>
                  <tr><td style='padding:6px;width:160px;'><b>API:</b></td><td style='padding:6px;'>{apiLabel}</td></tr>
                  <tr><td style='padding:6px;'><b>País:</b></td><td style='padding:6px;'>{countryName} ({result.Country})</td></tr>
                  <tr><td style='padding:6px;'><b>Endpoint:</b></td><td style='padding:6px;word-break:break-all;'>{result.Endpoint}</td></tr>
                  <tr><td style='padding:6px;'><b>Regla:</b></td><td style='padding:6px;'>{slow.Count} certificaciones &gt; {slow.ThresholdMs} ms en {slow.WindowMinutes} min (el contador se reinicia tras cada aviso)</td></tr>
                </table>
              </td></tr>
              <tr><td align='center' bgcolor='#F7630C' style='color:white;padding:8px;font-size:14px;'><b>TIEMPOS REGISTRADOS</b></td></tr>
              <tr><td style='padding:15px;'>
                <table width='100%' style='border-collapse:collapse;font-size:13px;'>
                  <tr><th style='text-align:left;padding:6px;border-bottom:2px solid #F7630C;'>Hora</th><th style='text-align:right;padding:6px;border-bottom:2px solid #F7630C;'>Tiempo</th></tr>
                  {filas}
                </table>
              </td></tr>
            </table>
            </body></html>
            """;
    }
    // END-FEAT::BE-672::2026-11-29::AHL::Cuerpo de la alerta de LENTITUD

    private static string ApiLabel(CertificationType type) => type switch
    {
        CertificationType.ASMX => "ASMX",
        CertificationType.NUC => "API NUC",
        CertificationType.API => "API V3",
        _ => type.ToString()
    };

    private static string CountryName(string code) => code switch
    {
        "GT" => "GUATEMALA",
        "GT2" => "GUATEMALA (SONDA .PAIS)",
        "SV" => "EL SALVADOR",
        "SV2" => "EL SALVADOR (SONDA .PAIS)",
        "CR" => "COSTA RICA",
        "DO" => "REPUBLICA DOMINICANA",
        "DO2" => "REPUBLICA DOMINICANA (SONDA .PAIS)",
        "PA" => "PANAMA",
        "PA2" => "PANAMA (SONDA .PAIS)",
        _ => code
    };
}
// END-FEAT::BE-665::2026-03-17::AHL::Servicio de notificación por email via SMTP (AWS SES SMTP)
