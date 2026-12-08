using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace AITools.Editor.ObjectEdit
{
    /// <summary> スナップショットのJSON変換。AIが部分的にReadしやすく、かつ行数が増えすぎない独自の整形をする </summary>
    public static class SnapshotJson
    {
        // 値がプリミティブか数値配列だけで、1行にしてもこの文字数以下のオブジェクトは1行にまとめる（参照やオーバーライド1件など）
        private const int InlineObjectMaxLength = 160;

        private static readonly JsonSerializer Serializer = JsonSerializer.Create(new JsonSerializerSettings
        {
            ContractResolver = new DefaultContractResolver { NamingStrategy = new CamelCaseNamingStrategy() },
            NullValueHandling = NullValueHandling.Ignore,
        });

        // 手書きJSONのキーの打ち間違いが黙って無視されないよう、読み込みでは未知のキーをエラーにする
        private static readonly JsonSerializer StrictSerializer = JsonSerializer.Create(new JsonSerializerSettings
        {
            ContractResolver = new DefaultContractResolver { NamingStrategy = new CamelCaseNamingStrategy() },
            NullValueHandling = NullValueHandling.Ignore,
            MissingMemberHandling = MissingMemberHandling.Error,
        });

        /// <summary> オブジェクトをJSONのトークンにする。キーはcamelCaseにし、nullは出力しない </summary>
        public static JToken ToToken(object value)
        {
            return JToken.FromObject(value, Serializer);
        }

        /// <summary> JSON文字列をオブジェクトに戻す。データモデルに無いキーがあればJsonSerializationExceptionになる </summary>
        public static T FromJson<T>(string json)
        {
            return JToken.Parse(json).ToObject<T>(StrictSerializer);
        }

        /// <summary> 整形したJSON文字列にする </summary>
        public static string Format(JToken token)
        {
            var builder = new StringBuilder();
            Write(builder, token, 0);
            return builder.ToString();
        }

        /// <summary> tokenをインデント付きで書き出す。1行にまとめてよいものは1行にする </summary>
        private static void Write(StringBuilder builder, JToken token, int depth)
        {
            if (IsInline(token))
            {
                builder.Append(token.ToString(Formatting.None));
                return;
            }

            var isObject = token is JObject;
            builder.Append(isObject ? '{' : '[').Append('\n');
            var children = token.Children().ToList();
            for (var index = 0; index < children.Count; index++)
            {
                builder.Append(' ', depth + 1);
                if (children[index] is JProperty property)
                {
                    builder.Append(JsonConvert.ToString(property.Name)).Append(':');
                    Write(builder, property.Value, depth + 1);
                }
                else
                {
                    Write(builder, children[index], depth + 1);
                }
                builder.Append(index < children.Count - 1 ? ",\n" : "\n");
            }
            builder.Append(' ', depth).Append(isObject ? '}' : ']');
        }

        /// <summary> 1行にまとめてよいトークンか </summary>
        private static bool IsInline(JToken token)
        {
            switch (token)
            {
                case JValue _:
                    return true;
                case JArray array:
                    return IsFlat(array);
                case JObject jObject:
                    return jObject.Properties().All(property => property.Value is JValue || property.Value is JArray inner && IsFlat(inner))
                        && jObject.ToString(Formatting.None).Length <= InlineObjectMaxLength;
                default:
                    return false;
            }
        }

        /// <summary> プリミティブか、プリミティブの配列だけを含む配列（Vectorや数値リスト等） </summary>
        private static bool IsFlat(JArray array)
        {
            return array.All(item => item is JValue || item is JArray inner && inner.All(value => value is JValue));
        }
    }
}
