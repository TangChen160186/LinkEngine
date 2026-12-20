using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Numerics;

namespace LinkEngine.Core;

public static class JsonUtil
{
    public static readonly JsonSerializerOptions Options = Create();

    public static JsonSerializerOptions Create(bool writeIndented = true)
    {
        var o = new JsonSerializerOptions
        {
            WriteIndented = writeIndented,
            IncludeFields = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        o.Converters.Add(new JsonStringEnumConverter());
        o.Converters.Add(new Vector2Converter());
        o.Converters.Add(new Vector3Converter());
        o.Converters.Add(new Vector4Converter());
        o.Converters.Add(new QuaternionConverter());
        o.Converters.Add(new Matrix4x4Converter());
        return o;
    }

    public static string Serialize<T>(T value, bool indented = true) => JsonSerializer.Serialize(value, indented ? Options : Create(false));
    public static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
    public static object Deserialize(string json, Type type) => JsonSerializer.Deserialize(json, type, Options);
    public static void SaveFile<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Serialize(value), new UTF8Encoding(false));
    }
    public static T LoadFile<T>(string path) => Deserialize<T>(File.ReadAllText(path));

    private static float[] ReadNumbers(ref Utf8JsonReader reader)
    {
        var list = new List<float>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray) break;
            if (reader.TokenType == JsonTokenType.Number) list.Add(reader.GetSingle());
        }
        return list.ToArray();
    }
    private static void WriteNumbers(Utf8JsonWriter writer, params float[] v)
    {
        writer.WriteStartArray(); foreach (var f in v) writer.WriteNumberValue(f); writer.WriteEndArray();
    }

    private sealed class Vector2Converter : JsonConverter<Vector2>
    {
        public override Vector2 Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) { var a = ReadNumbers(ref r); return a.Length >= 2 ? new(a[0], a[1]) : default; }
        public override void Write(Utf8JsonWriter w, Vector2 v, JsonSerializerOptions o) => WriteNumbers(w, v.X, v.Y);
    }
    private sealed class Vector3Converter : JsonConverter<Vector3>
    {
        public override Vector3 Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) { var a = ReadNumbers(ref r); return a.Length >= 3 ? new(a[0], a[1], a[2]) : default; }
        public override void Write(Utf8JsonWriter w, Vector3 v, JsonSerializerOptions o) => WriteNumbers(w, v.X, v.Y, v.Z);
    }
    private sealed class Vector4Converter : JsonConverter<Vector4>
    {
        public override Vector4 Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) { var a = ReadNumbers(ref r); return a.Length >= 4 ? new(a[0], a[1], a[2], a[3]) : default; }
        public override void Write(Utf8JsonWriter w, Vector4 v, JsonSerializerOptions o) => WriteNumbers(w, v.X, v.Y, v.Z, v.W);
    }
    private sealed class QuaternionConverter : JsonConverter<Quaternion>
    {
        public override Quaternion Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) { var a = ReadNumbers(ref r); return a.Length >= 4 ? Quaternion.Normalize(new(a[0], a[1], a[2], a[3])) : Quaternion.Identity; }
        public override void Write(Utf8JsonWriter w, Quaternion v, JsonSerializerOptions o) => WriteNumbers(w, v.X, v.Y, v.Z, v.W);
    }
    private sealed class Matrix4x4Converter : JsonConverter<Matrix4x4>
    {
        public override Matrix4x4 Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        {
            var a = ReadNumbers(ref r);
            if (a.Length < 16) return Matrix4x4.Identity;
            return new Matrix4x4(a[0], a[1], a[2], a[3], a[4], a[5], a[6], a[7], a[8], a[9], a[10], a[11], a[12], a[13], a[14], a[15]);
        }
        public override void Write(Utf8JsonWriter w, Matrix4x4 m, JsonSerializerOptions o) => WriteNumbers(w,
            m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44);
    }
}

public static class PathUtil
{
    public static string Normalize(string path) => path.Replace('\\', '/');
    public static string Relative(string root, string full)
    {
        try { return Normalize(Path.GetRelativePath(root, full)); } catch { return full; }
    }
    public static string SafeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim();
    }
    public static string SanitizeIdentifier(string name)
    {
        var sb = new StringBuilder();
        foreach (var c in name) sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
        if (sb.Length == 0 || char.IsDigit(sb[0])) sb.Insert(0, '_');
        return sb.ToString();
    }
}
