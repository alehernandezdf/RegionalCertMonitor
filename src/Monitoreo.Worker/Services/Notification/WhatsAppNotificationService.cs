// BEGIN-FEAT::BE-666::2026-03-17::AHL::Servicio de notificación por WhatsApp via Graph API (Meta WhatsApp Business)
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Monitoreo.Worker.Models;

namespace Monitoreo.Worker.Services.Notification;

public class WhatsAppNotificationService : INotificationService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<WhatsAppNotificationService> _logger;

    public WhatsAppNotificationService(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<WhatsAppNotificationService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task NotifyAsync(NotificationPayload payload, CancellationToken ct)
    {
        if (payload.Type != NotificationType.WhatsApp || payload.Recipients.Count == 0)
            return;

        var phoneNumberId = _configuration["WhatsApp:PhoneNumberId"];
        var token = _configuration["WhatsApp:Token"];
        var templateName = _configuration["WhatsApp:TemplateName"] ?? "monitoring_response_mp";
        var apiVersion = _configuration["WhatsApp:ApiVersion"] ?? "v17.0";

        if (string.IsNullOrWhiteSpace(phoneNumberId) || string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("WhatsApp NO enviado: configuracion incompleta (WhatsApp:PhoneNumberId/Token)");
            return;
        }

        var result = payload.Result;
        // FEAT::BE-672::2026-12-01::AHL::LENTITUD con plantilla Meta propia (WhatsApp:SlowTemplateName, tono de aviso, 4 params).
        // Si no esta configurada, cae a la plantilla de alerta (5 params) para no perder el aviso.
        var slowTemplateName = _configuration["WhatsApp:SlowTemplateName"];
        var useSlowTemplate = payload.SlowAlert is not null && !string.IsNullOrWhiteSpace(slowTemplateName);
        if (useSlowTemplate) templateName = slowTemplateName!;

        var pais = $"{CountryFlag(result.Country)} {CountryName(result.Country)}";
        var estado = payload.SlowAlert is null ? (result.ResultStatus ? "OK" : "FALLO") : "LENTO";
        var tiempo = payload.SlowAlert is null ? $"{result.TransactionTimeMs}ms" : $"max {payload.SlowAlert.MaxMs / 1000.0:0.0}s";
        var mensaje = payload.SlowAlert is { } slow
            ? (useSlowTemplate
                ? $"{slow.Samples.Count} certificaciones de mas de {slow.ThresholdMs / 1000.0:0.#}s en {slow.WindowMinutes} min ({slow.TimesSummary()})"
                : $"LENTITUD: {slow.Samples.Count} certificaciones de mas de {slow.ThresholdMs / 1000.0:0.#}s en {slow.WindowMinutes} min ({slow.TimesSummary()}). Respondieron OK, no es caida.")
            : result.EventErrorMessage;

        // Plantilla de alerta: body con pais, servicio|endpoint, estado, tiempo, mensaje.
        // Plantilla de lentitud: header con "PAIS .COM|.PAIS" (sin emoji: Meta no los admite en variables de encabezado) y body con servicio|endpoint, tiempo, mensaje.
        var bodyParameters = useSlowTemplate
            ? new object[]
            {
                new { type = "text", text = ServiceWithEndpoint(result) },
                new { type = "text", text = tiempo },
                new { type = "text", text = Sanitize(mensaje) }
            }
            : new object[]
            {
                new { type = "text", text = pais },
                // FIX::BE-672::2026-09-18::AHL::Incluir el endpoint exacto en el parametro de servicio (la plantilla Meta es fija, no admite lineas nuevas sin re-aprobacion)
                new { type = "text", text = ServiceWithEndpoint(result) },
                new { type = "text", text = estado },
                new { type = "text", text = tiempo },
                new { type = "text", text = Sanitize(mensaje) }
            };

        var client = _httpClientFactory.CreateClient("WhatsAppClient");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var url = $"https://graph.facebook.com/{apiVersion}/{phoneNumberId}/messages";

        foreach (var number in payload.Recipients)
        {
            var message = new
            {
                messaging_product = "whatsapp",
                to = number,
                type = "template",
                template = new
                {
                    name = templateName,
                    language = new { code = "es" },
                    components = useSlowTemplate
                        ? new object[]
                        {
                            new { type = "header", parameters = new object[] { new { type = "text", text = SlowHeader(result.Country) } } },
                            new { type = "body", parameters = bodyParameters }
                        }
                        : new object[] { new { type = "body", parameters = bodyParameters } }
                }
            };

            var json = JsonSerializer.Serialize(message);
            var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = await client.PostAsync(url, content, ct);

            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation("WhatsApp enviado a {Number} para {Country}/{CertType}",
                    number, result.Country, result.CertificationType);
            }
            else
            {
                var errorBody = await response.Content.ReadAsStringAsync(ct);
                _logger.LogWarning("WhatsApp falló para {Number}: {StatusCode} - {Error}",
                    number, response.StatusCode, errorBody[..Math.Min(300, errorBody.Length)]);
            }
        }
    }

    // Los parametros de plantilla de WhatsApp no aceptan saltos de linea ni tabs, y tienen limite de longitud.
    // Se recorta a 200 chars: el WhatsApp es el aviso rapido, el detalle completo va por correo.
    private static string Sanitize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "N/A";
        var clean = text.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
        while (clean.Contains("  ")) clean = clean.Replace("  ", " ");
        return clean.Length > 200 ? clean[..200] : clean;
    }

    // El endpoint va dentro del mismo parametro porque los params de plantilla Meta no aceptan saltos de linea
    private static string ServiceWithEndpoint(MonitoringResult result)
    {
        var label = ApiLabel(result.CertificationType);
        return string.IsNullOrWhiteSpace(result.Endpoint) ? label : $"{label} | {result.Endpoint}";
    }

    private static string ApiLabel(CertificationType type) => type switch
    {
        CertificationType.ASMX => "ASMX",
        CertificationType.NUC => "API NUC",
        CertificationType.API => "API V3",
        _ => type.ToString()
    };

    // Encabezado de la plantilla de lentitud: "GUATEMALA .COM" / "GUATEMALA .PAIS" (sin emoji, max 60 chars)
    private static string SlowHeader(string code)
    {
        var baseCode = code.EndsWith('2') ? code[..^1] : code;
        var sonda = code.EndsWith('2') ? ".PAIS" : ".COM";
        return $"{CountryName(baseCode)} {sonda}";
    }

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

    private static string CountryFlag(string code) => code switch
    {
        "GT" => "🇬🇹",
        "GT2" => "🇬🇹",
        "SV" => "🇸🇻",
        "SV2" => "🇸🇻",
        "CR" => "🇨🇷",
        "DO" => "🇩🇴",
        "DO2" => "🇩🇴",
        "PA" => "🇵🇦",
        "PA2" => "🇵🇦",
        _ => "🌐"
    };
}
// END-FEAT::BE-666::2026-03-17::AHL::Servicio de notificación por WhatsApp via Graph API (Meta WhatsApp Business)
