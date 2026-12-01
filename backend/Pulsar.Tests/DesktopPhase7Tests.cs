using Pulsar.Core;
using Pulsar.Server;
using Xunit;

namespace Pulsar.Tests;

public sealed class DesktopPhase7Tests
{
    [Fact]
    public void DesktopSettings_DefaultsAreSafeAndOptIn()
    {
        DesktopSettings defaults = DesktopSettings.Defaults;
        Assert.False(defaults.StartWithWindows);
        Assert.False(defaults.StartMinimized);
        Assert.True(defaults.MinimizeToTray);
        Assert.False(defaults.CloseToTray);
        Assert.False(defaults.AutoStartServerOnLaunch);
        Assert.Equal(ProtocolConstants.DefaultPort, defaults.PreferredPort);
    }

    [Fact]
    public void DesktopSettingsValidator_NormalizesInvalidPortsAndWhitespace()
    {
        DesktopSettings normalized = DesktopSettingsValidator.Normalize(new DesktopSettings
        {
            PreferredPort = 80,
            PreferredGpuId = "   ",
            PreferredInterfaceId = "  eth0  "
        });

        Assert.Equal(ProtocolConstants.DefaultPort, normalized.PreferredPort);
        Assert.Null(normalized.PreferredGpuId);
        Assert.Equal("eth0", normalized.PreferredInterfaceId);
        Assert.True(DesktopSettingsValidator.TryValidatePort("48720", out int port));
        Assert.Equal(48720, port);
        Assert.False(DesktopSettingsValidator.TryValidatePort("99999", out _));
    }

    [Fact]
    public void DesktopSettingsStore_PersistsAtomicallyAndRecoversFromCorruption()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "pulsar-settings-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new DesktopSettingsStore(tempDir);
            Assert.Equal(DesktopSettings.Defaults, store.Load());

            DesktopSettings saved = store.Save(new DesktopSettings
            {
                StartWithWindows = true,
                StartMinimized = true,
                CloseToTray = true,
                AutoStartServerOnLaunch = true,
                PreferredPort = 49100,
                PreferredGpuId = "gpu-rtx-4060"
            });

            DesktopSettings reloaded = store.Load();
            Assert.Equal(saved, reloaded);

            // Corrupt file should fall back cleanly to safe defaults
            File.WriteAllText(store.FilePath, "{corrupt json");
            Assert.Equal(DesktopSettings.Defaults, store.Load());
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void TrayLifecyclePolicy_EnforcesMinimizeCloseAndTooltipLimits()
    {
        var closeToTray = new DesktopSettings { MinimizeToTray = true, CloseToTray = true };
        Assert.True(TrayLifecyclePolicy.ShouldHideOnMinimize(closeToTray));
        Assert.True(TrayLifecyclePolicy.ShouldHideOnClose(closeToTray, explicitExit: false));
        Assert.False(TrayLifecyclePolicy.ShouldHideOnClose(closeToTray, explicitExit: true));

        string tooltip = TrayLifecyclePolicy.BuildTooltip(true, "192.168.100.250", 48720, 12);
        Assert.True(tooltip.Length <= 63);
        Assert.Contains("Running", tooltip);

        Assert.Equal(
            "\"C:\\Apps\\Pulsar.Desktop.exe\" --minimized",
            TrayLifecyclePolicy.BuildStartupCommandLine(@"C:\Apps\Pulsar.Desktop.exe", startMinimized: true));
        Assert.Equal(
            "\"C:\\Apps\\Pulsar.Desktop.exe\"",
            TrayLifecyclePolicy.BuildStartupCommandLine(@"C:\Apps\Pulsar.Desktop.exe", startMinimized: false));
    }

    [Fact]
    public void DiagnosticSanitizer_RedactsTokensSecretsAndPrivateKeys()
    {
        string raw =
            "Authorization: Bearer abc123.token_xyz | "
            + "url=http://127.0.0.1:48722/#live-preview=SecretPreviewToken999 | "
            + "X-Pulsar-Preview-Token: HeaderSecret777 | "
            + "\"inviteSecret\":\"myInviteSecret\" \"deviceSecret\":\"myDeviceSecret\" | "
            + "-----BEGIN PRIVATE KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQEF\n-----END PRIVATE KEY-----";

        string clean = DiagnosticSanitizer.SanitizeText(raw);
        Assert.DoesNotContain("abc123.token_xyz", clean);
        Assert.DoesNotContain("SecretPreviewToken999", clean);
        Assert.DoesNotContain("HeaderSecret777", clean);
        Assert.DoesNotContain("myInviteSecret", clean);
        Assert.DoesNotContain("myDeviceSecret", clean);
        Assert.DoesNotContain("MIIEvQIBADANBgkqhkiG9w0BAQEF", clean);
        Assert.Contains("[REDACTED]", clean);
        Assert.Contains("[REDACTED_PRIVATE_KEY]", clean);
    }

    [Fact]
    public void FrontendAssetLocator_PrefersInstalledProductionBundleOverDevOverride()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "pulsar-assets-" + Guid.NewGuid().ToString("N"));
        try
        {
            string appDir = Path.Combine(tempRoot, "installed");
            string installedDist = Path.Combine(appDir, "frontend", "dist");
            string devDist = Path.Combine(tempRoot, "dev-repo", "frontend", "dist");

            CreateFakeBundle(installedDist, "prod-build-2026");
            CreateFakeBundle(devDist, "dev-build-old");

            FrontendAssetResolution? resolved = FrontendAssetLocator.Resolve(appDir, devDist);
            Assert.NotNull(resolved);
            Assert.Equal("Installed", resolved!.SourceKind);
            Assert.Equal("prod-build-2026", resolved.BuildId);
            Assert.Equal(Path.GetFullPath(installedDist), resolved.DirectoryPath);

            // When installed bundle does not exist, falls back to dev override
            Directory.Delete(installedDist, recursive: true);
            FrontendAssetResolution? devResolved = FrontendAssetLocator.Resolve(appDir, devDist);
            Assert.NotNull(devResolved);
            Assert.Equal("Development", devResolved!.SourceKind);
            Assert.Equal("dev-build-old", devResolved.BuildId);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void QrCodeEncoder_EncodesRealisticPairingPayloadDeterministically()
    {
        string payload =
            "{\"protocolVersion\":1,\"hostId\":\"550e8400-e29b-41d4-a716-446655440000\","
            + "\"address\":\"192.168.1.6\",\"port\":48720,"
            + "\"certSha256Base64Url\":\"abcdefghijklmnopqrstuvwxyz0123456789ABCDEFG\","
            + "\"inviteSecret\":\"secret1234567890abcdefghijklmnopqrstuvwxyz\","
            + "\"expiresAt\":\"2026-12-01T12:00:00Z\"}";

        bool[,] m1 = QrCodeEncoder.Encode(payload);
        bool[,] m2 = QrCodeEncoder.Encode(payload);

        int size = m1.GetLength(0);
        int q = QrCodeEncoder.QuietZoneModules;
        Assert.Equal(size, m1.GetLength(1));
        Assert.True(size >= 57 + q * 2);
        Assert.False(m1[0, 0]); // Outer 4-module white quiet zone
        Assert.True(m1[q, q]); // Top-left finder corner
        Assert.True(m1[q, size - 1 - q]); // Top-right finder corner
        Assert.True(m1[size - 1 - q, q]); // Bottom-left finder corner

        for (int r = 0; r < size; r++)
            for (int c = 0; c < size; c++)
                Assert.Equal(m1[r, c], m2[r, c]);

        Assert.Throws<ArgumentException>(() => QrCodeEncoder.Encode(string.Empty));
    }

    [Fact]
    public void DeviceSecurityService_RenamesAndDisconnectsWithoutRevoking()
    {
        var grants = new InMemoryDeviceGrantStore();
        var identity = new InMemoryHostIdentityStore();
        var connections = new ConnectionRegistry();
        var security = new DeviceSecurityService(grants, identity, connections);

        ActiveInviteView invite = security.CreateInvitation("192.168.1.6", 48720, "cert-sha");
        string inviteSecret = System.Text.Json.JsonDocument.Parse(invite.QrPayloadJson)
            .RootElement.GetProperty("inviteSecret").GetString()!;

        string deviceId = Guid.NewGuid().ToString("D");
        string deviceSecret = CryptoHelpers.GenerateRandomBase64Url(32);

        PairingClaimOutcome claim = security.ClaimPairing(inviteSecret, new PairingClaimRequest(deviceId, deviceSecret, "Pixel 9"));
        Assert.Equal(PairingClaimOutcomeKind.Pending, claim.Kind);
        Assert.True(security.ApprovePendingClaim(deviceId));

        // Rename persists
        Assert.True(security.RenameDevice(deviceId, "Dashboard Phone"));
        Assert.False(security.RenameDevice(deviceId, "   "));
        Assert.Equal("Dashboard Phone", security.GetDevices().Single().DeviceName);

        // Register a live connection and disconnect without revoking
        SessionIssueOutcome sessionOutcome = security.IssueSession(deviceId, deviceSecret);
        Assert.Equal(SessionIssueOutcomeKind.Issued, sessionOutcome.Kind);
        Assert.True(security.TryValidateAccessToken(sessionOutcome.TokenResponse!.AccessToken, out AuthenticatedSession? auth));

        bool aborted = false;
        Assert.True(security.TryRegisterConnection("conn-1", auth!, () => aborted = true));
        Assert.Equal(1, connections.TotalActiveConnections);

        int disconnected = security.DisconnectDevice(deviceId);
        Assert.Equal(1, disconnected);
        Assert.True(aborted);
        Assert.Equal(0, connections.TotalActiveConnections);
        Assert.False(security.GetDevices().Single().Revoked);
    }

    private static void CreateFakeBundle(string distDir, string buildId)
    {
        string assetsDir = Path.Combine(distDir, "assets");
        Directory.CreateDirectory(assetsDir);
        File.WriteAllText(Path.Combine(distDir, "index.html"), "<!doctype html><title>Pulsar</title>");
        File.WriteAllText(Path.Combine(assetsDir, "index-test.js"), "console.log('ok');");
        File.WriteAllText(Path.Combine(distDir, "build-info.json"), $"{{\"buildId\":\"{buildId}\"}}");
    }
}
