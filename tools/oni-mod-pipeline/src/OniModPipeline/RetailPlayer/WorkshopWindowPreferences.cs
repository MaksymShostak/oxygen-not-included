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
            Scalar? session = null, numerator = null, denominator = null;
            int intTables = 0;
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                string table = parser.Consume<Scalar>().Value;
                if (table == "ints") intTables++;
                parser.Consume<MappingStart>();
                while (!parser.TryConsume<MappingEnd>(out _))
                {
                    var key = parser.Consume<Scalar>();
                    var value = parser.Consume<Scalar>();
                    if (table != "ints" || key.Value is not ("SESSION_ID" or "RefreshRateNumerator" or "RefreshRateDenominator")) continue;
                    if (key.Style != ScalarStyle.Plain || value.Style != ScalarStyle.Plain ||
                        text[(int)value.Start.Index..(int)value.End.Index] != value.Value) return false;
                    if (key.Value == "SESSION_ID" && session == null) session = value;
                    else if (key.Value == "RefreshRateNumerator" && numerator == null) numerator = value;
                    else if (key.Value == "RefreshRateDenominator" && denominator == null) denominator = value;
                    else return false;
                }
            }
            parser.Consume<DocumentEnd>();
            parser.Consume<StreamEnd>();
            if (session == null || !int.TryParse(session.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int id) ||
                id == int.MaxValue || session.Value != id.ToString(CultureInfo.InvariantCulture)) return false;

            string next = (id + 1).ToString(CultureInfo.InvariantCulture);
            bool Matches(params (Scalar Field, string Value)[] edits)
            {
                // Edit from the end so longer numbers never invalidate earlier scalar offsets.
                string expected = text;
                foreach (var (field, value) in edits.OrderByDescending(edit => edit.Field.Start.Index))
                    expected = expected[..(int)field.Start.Index] + value + expected[(int)field.End.Index..];
                return observed.AsSpan(bom).SequenceEqual(utf8.GetBytes(expected));
            }
            if (Matches((session, next))) return true;
            if (numerator?.Value != "60") return false;
            return Matches((session, next), (numerator, "32")) ||
                (intTables == 1 && denominator?.Value == "1" &&
                 Matches((session, next), (numerator, "532717282"), (denominator, "8888000")));
        }
        catch (Exception problem) when (problem is YamlException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}
