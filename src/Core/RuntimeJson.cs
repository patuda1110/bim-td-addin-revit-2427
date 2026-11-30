using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
#if NETFRAMEWORK
using System.Web.Script.Serialization;
#else
using System.Text.Json;
#endif
namespace BimTd.Core
{
    public static class RuntimeJson
    {
        public static object Parse(string json)
        {
            if (json == null || json.Length > 65536) throw new ArgumentException("Dữ liệu JSON quá lớn.");
#if NETFRAMEWORK
            return new JavaScriptSerializer { MaxJsonLength = 65536, RecursionLimit = 20 }.DeserializeObject(json);
#else
            using (var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 20 })) return ConvertElement(document.RootElement);
#endif
        }
#if !NETFRAMEWORK
        static object ConvertElement(JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Object: return value.EnumerateObject().ToDictionary(p => p.Name, p => ConvertElement(p.Value));
                case JsonValueKind.Array: return value.EnumerateArray().Select(ConvertElement).ToArray();
                case JsonValueKind.String: return value.GetString();
                case JsonValueKind.Number: long whole; return value.TryGetInt64(out whole) ? (object)whole : value.GetDouble();
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                default: return null;
            }
        }
#endif
        public static string Stringify(object value)
        {
            int budget = 10000;
            var normalized = Normalize(value, 0, ref budget);
#if NETFRAMEWORK
            string json = new JavaScriptSerializer { MaxJsonLength = 512 * 1024, RecursionLimit = 20 }.Serialize(normalized);
#else
            string json = JsonSerializer.Serialize(normalized);
#endif
            if (json.Length > 512 * 1024) throw new ArgumentException("Kết quả script quá lớn; hãy lọc hoặc phân trang.");
            return json;
        }
        static object Normalize(object value, int depth, ref int budget)
        {
            if (depth > 12 || --budget < 0) throw new ArgumentException("Kết quả quá sâu, quá nhiều phần tử hoặc có tham chiếu vòng.");
            if (value == null || value is string || value is bool) return value;
            var type = value.GetType();
            if (type.IsEnum) return value.ToString();
            if (value is DateTime) return ((DateTime)value).ToString("o");
            if (value is Guid) return value.ToString();
            if (value is double && (Double.IsNaN((double)value) || Double.IsInfinity((double)value)) || value is float && (Single.IsNaN((float)value) || Single.IsInfinity((float)value))) throw new ArgumentException("JSON không hỗ trợ số vô hạn/NaN.");
            if (value is byte || value is sbyte || value is short || value is ushort || value is int || value is uint || value is long || value is ulong || value is float || value is double || value is decimal) return value;
            var dictionary = value as IDictionary;
            if (dictionary != null)
            {
                var result = new Dictionary<string, object>();
                foreach (DictionaryEntry item in dictionary)
                {
                    if (!(item.Key is string)) throw new ArgumentException("Khóa JSON phải là chuỗi.");
                    result.Add((string)item.Key, Normalize(item.Value, depth + 1, ref budget));
                }
                return result;
            }
            var sequence = value as IEnumerable;
            if (sequence != null)
            {
                var items = new List<object>();
                foreach (var item in sequence) items.Add(Normalize(item, depth + 1, ref budget));
                return items.ToArray();
            }
            if (Attribute.IsDefined(type, typeof(CompilerGeneratedAttribute)) && type.Name.Contains("AnonymousType"))
            {
                var result = new Dictionary<string, object>();
                foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)) result.Add(property.Name, Normalize(property.GetValue(value, null), depth + 1, ref budget));
                return result;
            }
            throw new ArgumentException("Không trả trực tiếp đối tượng Revit/API. Chuyển sang ID, chuỗi, số, mảng, dictionary hoặc anonymous object.");
        }
    }
}
