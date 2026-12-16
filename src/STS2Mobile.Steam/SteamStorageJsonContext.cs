using System.Text.Json.Serialization;
using STS2Mobile.Steam.Auth;

namespace STS2Mobile.Steam;

[JsonSerializable(typeof(SteamCredentialStore.SteamProfile))]
[JsonSerializable(typeof(SteamCredentialStore.LegacyCredentials))]
internal partial class SteamStorageJsonContext : JsonSerializerContext;
