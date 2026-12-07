using System.Text;
using DSharpPlus.Entities;
using DSharpPlus.SlashCommands;
using Newtonsoft.Json;
using yuuka_chan.Common;
using yuuka_chan.Types.Request.Auth;

namespace yuuka_chan.Command
{
    [SlashCommandGroup("auth", "Authentication and User Management")]
    public class AuthCommand: ApplicationCommandModule
    {
    }

    public class NonAuthCommand: ApplicationCommandModule
    {
        private string _authApi => Program.URL + "/api/auth";

        [SlashCommand("register", "Register new user to the system")]
        public async Task RegisterNewUser(InteractionContext ctx,
            [Option("display_name", "Display name (Optional)")] string? displayName = null)
        {
            await ctx.DeferAsync();

            // errors are turned into the red embed by Program.OnSlashCommandErrored
            var payload = new RegisterUserReq
            {
                UserId = ctx.User.Id.ToString(),
                PlatformId = int.Parse(YuukaConstants.PLATFORM_ID),
                // no display_name given: server nickname, else the Discord username
                DisplayName = string.IsNullOrWhiteSpace(displayName)
                    ? (ctx.Member?.DisplayName ?? ctx.User.Username)
                    : displayName.Trim(),
            };
            StringContent content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json");
            HttpResponseMessage response = await Program.PostAuthorizedAsync(_authApi + "/register/third", ctx.User.Id, content);
            string responseBody = await Program.ReadBodyOrThrowAsync(response);

            var embed = new DiscordEmbedBuilder
            {
                Title = "Registration Status",
                Description = responseBody,
                Color = DiscordColor.Green,
            };

            await ctx.EditResponseAsync(new DiscordWebhookBuilder()
                .AddEmbed(embed)
                .WithContent("Register status."));
        }
    }
}
