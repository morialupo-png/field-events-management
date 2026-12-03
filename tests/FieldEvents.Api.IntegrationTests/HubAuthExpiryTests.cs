using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.IdentityModel.Tokens;

namespace FieldEvents.Api.IntegrationTests;

public sealed class HubAuthExpiryTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _f;
    public HubAuthExpiryTests(ApiFactory f) => _f = f;

    [Fact]
    public async Task Hub_connection_is_closed_when_the_token_expires()
    {
        // Start the server first (database setup can take seconds), so the short token is still valid at connect.
        await _f.CreateClient().GetAsync("/health");
        var conn = await _f.ConnectHubAsync(ShortLivedToken(ApiFactory.Tech1Id, TimeSpan.FromSeconds(5)));
        var closed = new TaskCompletionSource();
        conn.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };

        var finished = await Task.WhenAny(closed.Task, Task.Delay(TimeSpan.FromSeconds(30)));

        Assert.Same(closed.Task, finished);
        await conn.DisposeAsync();
    }

    private static string ShortLivedToken(Guid userId, TimeSpan lifetime)
    {
        var now = DateTime.UtcNow;
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(ApiFactory.JwtSigningKey));
        var jwt = new JwtSecurityToken("field-events", "field-events-clients",
            [new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()), new Claim("role", "Technician")],
            now, now.Add(lifetime), new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }
}
