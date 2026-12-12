using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>JSON settings for the retail runner, companion messages and saved observations.</summary>
internal static class RetailPlayerJson
{
    internal static JsonSerializerOptions Options => JsonSerializerOptions.Web;
}
