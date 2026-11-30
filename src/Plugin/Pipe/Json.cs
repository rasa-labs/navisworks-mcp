using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;

namespace NavisworksMcp.Plugin.Pipe
{
    /// <summary>
    /// JSON via System.Web.Extensions (part of .NET Framework) so the plugin ships no third-party
    /// assemblies that could clash with what Navisworks or other add-ins load.
    /// </summary>
    internal static class Json
    {
        private static JavaScriptSerializer Create() =>
            new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 512 };

        public static string Serialize(object value) => Create().Serialize(Normalize(value));

        public static Dictionary<string, object> ParseObject(string json) =>
            Create().DeserializeObject(json) as Dictionary<string, object>
            ?? throw new FormatException("Expected a JSON object.");

        /// <summary>
        /// JavaScriptSerializer writes enums as numbers and dates as "\/Date()\/". Convert those to
        /// readable strings before serializing, and drop NaN/Infinity which are not valid JSON.
        /// </summary>
        public static object Normalize(object value)
        {
            switch (value)
            {
                case null: return null;
                case string s: return s;
                case Enum e: return e.ToString();
                case DateTime dt: return dt.ToString("o", CultureInfo.InvariantCulture);
                case DateTimeOffset dto: return dto.ToString("o", CultureInfo.InvariantCulture);
                case Guid g: return g.ToString();
                case double d: return double.IsNaN(d) || double.IsInfinity(d) ? (object)null : Math.Round(d, 6);
                case float f: return float.IsNaN(f) || float.IsInfinity(f) ? (object)null : Math.Round(f, 6);
                case bool or int or long or short or byte or uint or ulong or decimal: return value;
                case IDictionary dict:
                    var result = new Dictionary<string, object>();
                    foreach (DictionaryEntry entry in dict)
                        result[Convert.ToString(entry.Key, CultureInfo.InvariantCulture)] = Normalize(entry.Value);
                    return result;
                case IEnumerable list:
                    return list.Cast<object>().Select(Normalize).ToList();
                default:
                    var type = value.GetType();
                    // Anonymous / plain objects: copy public properties.
                    var props = type.GetProperties();
                    if (props.Length == 0) return value.ToString();
                    var obj = new Dictionary<string, object>();
                    foreach (var p in props)
                    {
                        if (p.GetIndexParameters().Length > 0) continue;
                        object v;
                        try { v = p.GetValue(value, null); }
                        catch (Exception ex) { v = "<error: " + ex.Message + ">"; }
                        obj[p.Name] = Normalize(v);
                    }
                    return obj;
            }
        }
    }

    /// <summary>Case-insensitive accessor for the "args" object of a request.</summary>
    internal sealed class Args
    {
        private readonly Dictionary<string, object> _values;

        public Args(IDictionary<string, object> values)
        {
            _values = values == null
                ? new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, object>(values, StringComparer.OrdinalIgnoreCase);
        }

        public static readonly Args Empty = new Args(null);

        public bool Has(string key) => _values.TryGetValue(key, out var v) && v != null && !(v is string s && s.Length == 0);

        public object Raw(string key) => _values.TryGetValue(key, out var v) ? v : null;

        public string Str(string key, string defaultValue = null) =>
            Has(key) ? Convert.ToString(_values[key], CultureInfo.InvariantCulture) : defaultValue;

        public string RequireStr(string key) =>
            Str(key) ?? throw new CommandException($"Missing required argument '{key}'.");

        public int Int(string key, int defaultValue)
        {
            if (!Has(key)) return defaultValue;
            try { return Convert.ToInt32(_values[key], CultureInfo.InvariantCulture); }
            catch { throw new CommandException($"Argument '{key}' must be an integer."); }
        }

        public double? Double(string key)
        {
            if (!Has(key)) return null;
            try { return Convert.ToDouble(_values[key], CultureInfo.InvariantCulture); }
            catch { throw new CommandException($"Argument '{key}' must be a number."); }
        }

        public bool Bool(string key, bool defaultValue)
        {
            if (!Has(key)) return defaultValue;
            var v = _values[key];
            if (v is bool b) return b;
            return bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out var parsed) ? parsed : defaultValue;
        }

        public List<string> StrList(string key)
        {
            if (!Has(key)) return new List<string>();
            var v = _values[key];
            if (v is string s) return new List<string> { s };
            if (v is IEnumerable e)
                return e.Cast<object>().Where(o => o != null).Select(o => Convert.ToString(o, CultureInfo.InvariantCulture)).ToList();
            return new List<string> { Convert.ToString(v, CultureInfo.InvariantCulture) };
        }

        public List<Args> ObjList(string key)
        {
            if (!Has(key)) return new List<Args>();
            if (_values[key] is IEnumerable e && !(_values[key] is string))
                return e.Cast<object>().OfType<IDictionary<string, object>>().Select(d => new Args(d)).ToList();
            throw new CommandException($"Argument '{key}' must be an array of objects.");
        }

        public int Limit(int defaultValue = 100, int max = 5000) => Math.Max(1, Math.Min(Int("limit", defaultValue), max));
        public int Offset() => Math.Max(0, Int("offset", 0));
    }

    /// <summary>An error whose message is safe and useful to show to the AI client.</summary>
    internal sealed class CommandException : Exception
    {
        public CommandException(string message) : base(message) { }
    }
}
