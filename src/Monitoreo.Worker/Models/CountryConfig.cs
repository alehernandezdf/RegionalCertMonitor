// BEGIN-FEAT::BE-669::2026-03-17::AHL::Record de configuración multi-país con todos los campos de monitoreo, notificación, PFX, QR, CUFE y NUC auth
namespace Monitoreo.Worker.Models;

public record CountryConfig
{
    public required string CountryCode { get; init; }
    public bool Enabled { get; init; }
    public int MonitoringIntervalSeconds { get; init; } = 300;
    public int AlertThresholdMs { get; init; } = 30000;

    // FEAT::BE-672::2026-11-29::AHL::Alerta de LENTITUD: si hay SlowAlertCount certificaciones exitosas con mas de
    // AlertThresholdMs dentro de SlowAlertWindowMinutes, se avisa una vez y el contador se reinicia.
    public bool SlowAlertEnabled { get; init; } = true;
    public int SlowAlertCount { get; init; } = 3;
    public int SlowAlertWindowMinutes { get; init; } = 3;

    // Endpoints
    public required string AsmxEndpoint { get; init; }
    public required string NucLoginEndpoint { get; init; }
    public required string NucCertEndpoint { get; init; }

    // Templates
    public required string AsmxTemplatePath { get; init; }
    public required string NucTemplatePath { get; init; }

    // Identity
    public required string TaxId { get; init; }
    public required string Requestor { get; init; }
    public required string NucUsername { get; init; }

    // NUC Authentication
    public required string NucAuthMode { get; init; } // "dynamic" | "static"
    public string? NucUsernameFormat { get; init; }
    public string? NucCredentialSecretArn { get; init; }

    // PFX Signing (PA, DO)
    public bool RequiresPfxSignature { get; init; }
    public string? PfxSecretArn { get; init; }
    public string? PfxPasswordSecretArn { get; init; }

    // QR Generation (PA)
    public bool RequiresQrGeneration { get; init; }
    public string? QrCode { get; init; }

    // CUFE Generation (PA)
    public bool RequiresCufe { get; init; }

    // API FEL (GT)
    public bool ApiEnabled { get; init; }
    public string? ApiEndpoint { get; init; }
    public string? ApiLoginEndpoint { get; init; }
    public string? ApiTransactionType { get; init; }
    public string? ApiUsernameParam { get; init; }
    public string? ApiResponseFormat { get; init; } // "XML" o "JSON"

    // FEAT::BE-672::2026-09-18::AHL::Bases de numeracion NUC parametrizables por sonda.
    // Defaults = valores historicos; las sondas de ruta .pais (SV2/DO2/PA2) usan bases propias para no colisionar con su sonda .com hermana.
    public long NucConsecutivoBase { get; init; } = 9900000;           // Consecutivo (CR) / Secuencia (DO), 10 digitos
    public long NucSecuencialBase { get; init; } = 400000000000;       // Secuencial (SV), 15 digitos
    public long NucNumeroDFBase { get; init; } = 1140000000;           // NumeroDF (PA)
    public long NucCodigoSeguridadBase { get; init; } = 800000;        // CodigoSeguridad (PA), 9 digitos

    // ASMX transaction type (varía por país)
    public string AsmxTransactionType { get; init; } = "CERTIFICATE_FE";
    public string? AsmxUsernameFormat { get; init; }

    // Timezone por país
    public string TimeZoneId { get; init; } = "America/Guatemala";

    // Notifications — Email
    public IReadOnlyList<string> EmailRecipients { get; init; } = [];
    public bool NotificationsEmailEnabled { get; init; } = true;

    // Notifications — WhatsApp
    public IReadOnlyList<string> WhatsAppNumbers { get; init; } = [];
    public bool NotificationsWhatsAppEnabled { get; init; } = true;
    public string? WhatsAppTokenSecretArn { get; init; }

    // Notification cooldown
    public int NotificationCooldownMinutes { get; init; } = 15;
}
// END-FEAT::BE-669::2026-03-17::AHL::Record de configuración multi-país con todos los campos de monitoreo, notificación, PFX, QR, CUFE y NUC auth
