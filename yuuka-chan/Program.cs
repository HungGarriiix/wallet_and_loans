using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.Interactivity;
using DSharpPlus.Interactivity.Extensions;
using DSharpPlus.SlashCommands;
using DSharpPlus.SlashCommands.EventArgs;
using yuuka_chan.Command;
using yuuka_chan.Common;
using yuuka_chan.Types;
using yuuka_chan.Types.Response.Auth;

namespace yuuka_chan
{
    public class Program
    {
        public static DiscordClient Client { get; set; }
        public static InteractivityExtension Interactivity { get; private set; }
        public static SlashCommandsExtension Commands { get; private set; }
        public static string URL { get; private set; }
        public static ulong GuildID { get; private set; }
        public static HttpClient Service { get; private set; } = new HttpClient();

        private static readonly Dictionary<ulong, string> _tokenCache = new();

        public static async Task<string> GetTokenAsync(ulong discordUserId)
        {
            if (_tokenCache.ContainsKey(discordUserId))
                return _tokenCache[discordUserId];

            var payload = JsonConvert.SerializeObject(new { userName = discordUserId.ToString() });
            var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var response = await Service.PostAsync(URL + "/api/auth/login", content);
            var body = await ReadBodyOrThrowAsync(response);
            var loginRes = DeserializeOrThrow<LoginRes>(body);
            _tokenCache[discordUserId] = loginRes.Token;
            return loginRes.Token;
        }

        public const string SERVER_ERROR_MESSAGE = "Something went wrong on the server. Please try again later.";
        public const string EMPTY_RESPONSE_MESSAGE = "The server returned an empty response. Please try again.";
        public const string UNEXPECTED_ERROR_MESSAGE = "Something went wrong. Please try again.";
        private const int EMBED_DESCRIPTION_LIMIT = 4096;

        // Reads the response body; on a non-success status throws with a message the user can see.
        // 4xx keeps the backend's message, 5xx never shows the body (it may hold a stack trace).
        public static async Task<string> ReadBodyOrThrowAsync(HttpResponseMessage response)
        {
            string body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode >= 500)
                    throw new UserFacingException(SERVER_ERROR_MESSAGE);
                throw new UserFacingException(string.IsNullOrWhiteSpace(body)
                    ? $"Request failed: {(int)response.StatusCode} {response.ReasonPhrase}"
                    : body);
            }
            return body;
        }

        // Deserializes a response body; an empty or "null" body becomes a message for the user
        public static T DeserializeOrThrow<T>(string body)
        {
            return JsonConvert.DeserializeObject<T>(body) ?? throw new UserFacingException(EMPTY_RESPONSE_MESSAGE);
        }

        // Parses a DD-MM-YYYY date option, with a readable message when the format is wrong
        public static DateTime ParseDateOrThrow(string value)
        {
            if (!DateTime.TryParseExact(value, "dd-MM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date))
                throw new UserFacingException($"\"{value}\" is not a valid date. Use the format DD-MM-YYYY, e.g. 25-11-2026.");
            return date;
        }

        private static DiscordEmbedBuilder BuildEmbed(string title, string message, DiscordColor color)
        {
            // Discord rejects the whole reply when an embed description is over 4096 characters
            if (message.Length > EMBED_DESCRIPTION_LIMIT)
                message = message[..(EMBED_DESCRIPTION_LIMIT - 3)] + "...";
            return new DiscordEmbedBuilder
            {
                Title = title,
                Description = message,
                Color = color,
            };
        }

        private static DiscordEmbedBuilder BuildErrorEmbed(string message)
        {
            return BuildEmbed("Error", message, DiscordColor.Red);
        }

        public static Task SendErrorAsync(InteractionContext ctx, string message)
        {
            return ctx.EditResponseAsync(new DiscordWebhookBuilder().AddEmbed(BuildErrorEmbed(message)));
        }

        // A neutral (not red) reply, e.g. the backend telling the user a list is empty
        public static Task SendInfoAsync(InteractionContext ctx, string title, string message)
        {
            return ctx.EditResponseAsync(new DiscordWebhookBuilder().AddEmbed(BuildEmbed(title, message, DiscordColor.Blurple)));
        }

        // Every exception a slash command does not catch ends up here and becomes the red error embed
        private static async Task OnSlashCommandErrored(SlashCommandsExtension sender, SlashCommandErrorEventArgs e)
        {
            string message = e.Exception is UserFacingException ? e.Exception.Message : UNEXPECTED_ERROR_MESSAGE;
            if (e.Exception is not UserFacingException)
                Client.Logger.LogError(e.Exception, "Slash command /{Command} failed", e.Context.QualifiedName);

            try
            {
                await SendErrorAsync(e.Context, message);
            }
            catch (Exception editEx)
            {
                // the command may have failed before DeferAsync, so there is no response to edit yet
                try
                {
                    await e.Context.CreateResponseAsync(InteractionResponseType.ChannelMessageWithSource,
                        new DiscordInteractionResponseBuilder().AddEmbed(BuildErrorEmbed(message)));
                }
                catch (Exception createEx)
                {
                    Client.Logger.LogError(new AggregateException(editEx, createEx), "Could not send the error message for /{Command}", e.Context.QualifiedName);
                }
            }
        }

        public static async Task<HttpResponseMessage> GetAuthorizedAsync(string url, ulong discordUserId)
        {
            var token = await GetTokenAsync(discordUserId);
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.Add("X-Session-Id", discordUserId.ToString());
            req.Headers.Add("X-Platform-Id", YuukaConstants.PLATFORM_ID);
            return await Service.SendAsync(req);
        }

        public static async Task<HttpResponseMessage> PostAuthorizedAsync(string url, ulong discordUserId, HttpContent body)
        {
            var token = await GetTokenAsync(discordUserId);
            var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = body };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.Add("X-Session-Id", discordUserId.ToString());
            req.Headers.Add("X-Platform-Id", YuukaConstants.PLATFORM_ID);
            return await Service.SendAsync(req);
        }

        public static async Task<HttpResponseMessage> PutAuthorizedAsync(string url, ulong discordUserId, HttpContent body)
        {
            var token = await GetTokenAsync(discordUserId);
            var req = new HttpRequestMessage(HttpMethod.Put, url) { Content = body };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.Add("X-Session-Id", discordUserId.ToString());
            req.Headers.Add("X-Platform-Id", YuukaConstants.PLATFORM_ID);
            return await Service.SendAsync(req);
        }

        public static async Task<HttpResponseMessage> PatchAuthorizedAsync(string url, ulong discordUserId, HttpContent body)
        {
            var token = await GetTokenAsync(discordUserId);
            var req = new HttpRequestMessage(HttpMethod.Patch, url) { Content = body };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.Add("X-Session-Id", discordUserId.ToString());
            req.Headers.Add("X-Platform-Id", YuukaConstants.PLATFORM_ID);
            return await Service.SendAsync(req);
        }

        public static async Task<HttpResponseMessage> DeleteAuthorizedAsync(string url, ulong discordUserId)
        {
            var token = await GetTokenAsync(discordUserId);
            var req = new HttpRequestMessage(HttpMethod.Delete, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.Add("X-Session-Id", discordUserId.ToString());
            req.Headers.Add("X-Platform-Id", YuukaConstants.PLATFORM_ID);
            return await Service.SendAsync(req);
        }

        public static async Task Main(string[] args)
        {
            var configJson = await LoadConfigAsync();

            var config = new DiscordConfiguration()
            {
                Token = configJson.Token,
                TokenType = TokenType.Bot,
                Intents = DiscordIntents.All,
                AutoReconnect = true,
                MinimumLogLevel = LogLevel.Debug
            };

            URL = configJson.URL;
            GuildID = configJson.GuildID;
            HttpClientHandler clientHandler = new HttpClientHandler()
            {
                ServerCertificateCustomValidationCallback = (sender, cert, chain, sslPolicyErrors) => { return true; },
                CookieContainer = new CookieContainer()
            };
            Service = new HttpClient(clientHandler);

            Client = new DiscordClient(config);
            Interactivity = Client.UseInteractivity(new InteractivityConfiguration());

            var slash = Client.UseSlashCommands();
            slash.SlashCommandErrored += OnSlashCommandErrored;
            slash.RegisterCommands<BillCommand>(GuildID);
            slash.RegisterCommands<WalletCommand>(GuildID);
            slash.RegisterCommands<AuthCommand>(GuildID);
            slash.RegisterCommands<NonAuthCommand>(GuildID);

            await Client.ConnectAsync();
            await Task.Delay(-1);
        }

        private static async Task<ConfigJSON> LoadConfigAsync()
        {
            string configPath = "config.json";
            if (!File.Exists(configPath))
            {
                configPath = Path.Combine("yuuka-chan", "config.json");
            }

            if (!File.Exists(configPath))
            {
                throw new FileNotFoundException("Could not find config.json");
            }

            var json = await File.ReadAllTextAsync(configPath);
            return JsonConvert.DeserializeObject<ConfigJSON>(json) ?? throw new Exception("Failed to deserialize config.json");
        }
    }
}
