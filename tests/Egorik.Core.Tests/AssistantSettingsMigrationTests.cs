using Egorik.Infrastructure.Persistence;

namespace Egorik.Core.Tests;

[TestClass]
public sealed class AssistantSettingsMigrationTests
{
    [TestMethod]
    public async Task LoadAsync_OldSettingsAddEmptyDocumentAllowlistWithoutLosingAliases()
    {
        var root = Path.Combine(Path.GetTempPath(), "EgorikTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var paths = new ApplicationDataPaths(root);
            await File.WriteAllTextAsync(
                paths.SettingsFile,
                """
                {
                  "assistantName": "Тест",
                  "applications": { "Моё приложение": "demo.exe" },
                  "sites": { "Мой сайт": "https://example.com" }
                }
                """);
            var service = new JsonAssistantSettingsService(paths);

            await service.LoadAsync();

            Assert.AreEqual("Тест", service.Current.AssistantName);
            Assert.AreEqual("demo.exe", service.Current.Applications["моё приложение"]);
            Assert.AreEqual("https://example.com", service.Current.Sites["мой сайт"]);
            Assert.AreEqual("Калининград", service.Current.DefaultWeatherCity);
            Assert.AreEqual(string.Empty, service.Current.AudioInputDeviceId);
            Assert.IsFalse(service.Current.DetailedFailureInformation);
            Assert.IsFalse(service.Current.ShortResponses);
            Assert.IsFalse(service.Current.StartWithSystem);
            Assert.IsFalse(service.Current.DiscordIncomingCallsEnabled);
            var appId = service.Current.ApplicationIds["моё приложение"];
            var siteId = service.Current.SiteIds["мой сайт"];
            await service.LoadAsync();
            Assert.AreEqual(appId, service.Current.ApplicationIds["моё приложение"]);
            service.Current.VoicePhrases.Add(new("builtin", "media.next", "дальше"));
            service.Current.VoiceAliases.Add(new("builtin/sites", siteId, "портал"));
            service.Current.DetailedFailureInformation = true;
            service.Current.ShortResponses = true;
            service.Current.StartWithSystem = true;
            service.Current.DiscordIncomingCallsEnabled = true;
            service.Current.AudioInputDeviceId = "{0.0.1.00000000}.{fixed-device-id}";
            service.Current.DefaultWeatherCity = "Москва";
            await service.SaveAsync();
            await service.LoadAsync();
            Assert.AreEqual("Москва", service.Current.DefaultWeatherCity);
            Assert.IsTrue(service.Current.DetailedFailureInformation);
            Assert.IsTrue(service.Current.ShortResponses);
            Assert.IsTrue(service.Current.StartWithSystem);
            Assert.IsTrue(service.Current.DiscordIncomingCallsEnabled);
            Assert.AreEqual("{0.0.1.00000000}.{fixed-device-id}", service.Current.AudioInputDeviceId);
            Assert.AreEqual("demo.exe", service.Current.Applications["моё приложение"]);
            Assert.AreEqual(siteId, service.Current.SiteIds["мой сайт"]);
            Assert.IsTrue(service.Current.VoicePhrases.Remove(new("builtin", "media.next", "дальше")));
            Assert.IsTrue(service.Current.VoiceAliases.Remove(new("builtin/sites", siteId, "портал")));
            await service.SaveAsync();
            await service.LoadAsync();
            Assert.IsEmpty(service.Current.VoicePhrases);
            Assert.IsEmpty(service.Current.VoiceAliases);
            Assert.IsEmpty(service.Current.Documents);
            Assert.IsEmpty(service.Current.EnabledPlugins);
            Assert.IsEmpty(service.Current.TrustedPluginFingerprints);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
