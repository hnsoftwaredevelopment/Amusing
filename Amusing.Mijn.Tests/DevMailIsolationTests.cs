using System.Net;
using System.Net.Sockets;
using Amusing.Mijn.Services;
using Microsoft.Extensions.Configuration;

namespace Amusing.Mijn.Tests;

public sealed class DevMailIsolationTests
{
    [Fact]
    public async Task OutboundBlockUsesPickupEvenWithTestSmtpConfigured()
    {
        var pickup = Directory.CreateTempSubdirectory("amusing-dev-mail-");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Amusing:BlockOutboundMail"] = "true",
            ["EnrollmentMail:TestSmtpEnabled"] = "true",
            ["EnrollmentMail:Host"] = "127.0.0.1",
            ["EnrollmentMail:Port"] = ((IPEndPoint)listener.LocalEndpoint).Port.ToString(),
            ["EnrollmentMail:PickupDirectory"] = pickup.FullName,
        }).Build();

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await MijnMail.DeliverAsync(configuration, "original@example.invalid", "Proef", "Synthetische mail",
                timeout.Token, testRecipient: "redirect@example.test");

            var message = await File.ReadAllTextAsync(Assert.Single(pickup.GetFiles("*.eml")).FullName);
            Assert.Contains("To: mailopvang@example.invalid", message);
            Assert.DoesNotContain("original@example.invalid", message);
            Assert.DoesNotContain("redirect@example.test", message);
            Assert.False(listener.Pending());
        }
        finally
        {
            pickup.Delete(recursive: true);
        }
    }
}
