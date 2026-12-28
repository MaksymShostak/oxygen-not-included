using System.Globalization;
using System.Text;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Compare against verified staged 1080p bytes only. The caller establishes ownership and exit.</summary>
internal static class WorkshopWindowPreferences
{
    internal static bool MatchesExit(byte[] staged, byte[] observed)
    {
        try
        {
            var utf8 = new UTF8Encoding(false, true);
            int bom = staged.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
            if (!observed.AsSpan().StartsWith(staged.AsSpan(0, bom))) return false;
            string text = utf8.GetString(staged.AsSpan(bom));
            using var input = new StringReader(text);
            var parser = new Parser(new Scanner(input, false));
            parser.Consume<StreamStart>();
            parser.Consume<DocumentStart>();
            parser.Consume<MappingStart>();
            Scalar? session = null, refresh = null;
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                string table = parser.Consume<Scalar>().Value;
                parser.Consume<MappingStart>();
                while (!parser.TryConsume<MappingEnd>(out _))
                {
                    var key = parser.Consume<Scalar>();
                    var value = parser.Consume<Scalar>();
                    if (table != "ints" || key.Value is not ("SESSION_ID" or "RefreshRateNumerator")) continue;
                    if (key.Style != ScalarStyle.Plain || value.Style != ScalarStyle.Plain ||
                        text[(int)value.Start.Index..(int)value.End.Index] != value.Value) return false;
                    if (key.Value == "SESSION_ID" && session == null) session = value;
                    else if (key.Value == "RefreshRateNumerator" && refresh == null) refresh = value;
                    else return false;
                }
            }
            parser.Consume<DocumentEnd>();
            parser.Consume<StreamEnd>();
            if (session == null || !int.TryParse(session.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int id) ||
                id == int.MaxValue || session.Value != id.ToString(CultureInfo.InvariantCulture)) return false;

            string next = (id + 1).ToString(CultureInfo.InvariantCulture);
            bool Matches(string source)
            {
                string expected = source[..(int)session.Start.Index] + next + source[(int)session.End.Index..];
                return observed.AsSpan(bom).SequenceEqual(utf8.GetBytes(expected));
            }
            // Apply the same-length refresh edit first so the session offsets stay valid at digit boundaries.
            return Matches(text) || (refresh?.Value == "60" &&
                Matches(text[..(int)refresh.Start.Index] + "32" + text[(int)refresh.End.Index..]));
        }
        catch (Exception problem) when (problem is YamlException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}
