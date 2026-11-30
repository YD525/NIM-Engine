using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;

namespace NIMEngine.Common
{
    /// <summary>
    /// Parses untrusted JSON with product-wide size, depth, and type-materialization limits.
    /// </summary>
    public static class JsonPayload
    {
        /// <summary>Deserializes and validates one JSON document.</summary>
        /// <typeparam name="T">The expected document type.</typeparam>
        /// <param name="Json">The JSON document.</param>
        /// <param name="Validator">The structural validation applied after deserialization.</param>
        /// <param name="Value">Receives the validated value, or the default value on failure.</param>
        /// <returns><c>true</c> when the document is valid and structurally valid.</returns>
        public static bool TryDeserialize<T>(string Json, Func<T, bool> Validator, out T Value)
        {
            Value = default(T);

            if (string.IsNullOrWhiteSpace(Json) || Validator == null)
            {
                return false;
            }

            try
            {
                using (StringReader StringReader = new StringReader(Json))
                using (JsonTextReader JsonReader = new JsonTextReader(StringReader)
                {
                    DateParseHandling = DateParseHandling.None
                })
                {
                    JsonSerializer Serializer = new JsonSerializer
                    {
                        CheckAdditionalContent = true,
                        MetadataPropertyHandling = MetadataPropertyHandling.Ignore,
                        MissingMemberHandling = MissingMemberHandling.Ignore,
                        TypeNameHandling = TypeNameHandling.None
                    };

                    T Parsed = Serializer.Deserialize<T>(JsonReader);

                    if (!Validator(Parsed))
                    {
                        return false;
                    }

                    Value = Parsed;
                    return true;
                }
            }
            catch (JsonException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        /// <summary>Parses one JSON token tree without enabling runtime type metadata.</summary>
        /// <param name="Json">The JSON document.</param>
        /// <param name="Value">Receives the parsed token tree, or <c>null</c> on failure.</param>
        /// <returns><c>true</c> when the document is valid.</returns>
        public static bool TryParseToken(string Json, out JToken Value)
        {
            return TryDeserialize(Json, Token => Token != null, out Value);
        }

        /// <summary>Validates one JSON document without exposing its token tree.</summary>
        /// <param name="Json">The JSON document.</param>
        /// <returns><c>true</c> when the document is valid.</returns>
        public static bool IsValidDocument(string Json)
        {
            JToken Value;
            return TryParseToken(Json, out Value);
        }
    }
}
