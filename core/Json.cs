using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;

namespace FormInbox.Core
{
    /// <summary>
    /// JSON via DataContractJsonSerializer: part of .NET Framework and .NET, so the plugin
    /// sandbox needs no extra assembly and no binding redirects.
    /// </summary>
    public static class Json
    {
        private static readonly DataContractJsonSerializerSettings Settings = new DataContractJsonSerializerSettings
        {
            UseSimpleDictionaryFormat = true,
        };

        public static string Serialize<T>(T value)
        {
            var serializer = new DataContractJsonSerializer(typeof(T), Settings);
            using (var stream = new MemoryStream())
            {
                serializer.WriteObject(stream, value);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        public static T Deserialize<T>(string json)
        {
            var serializer = new DataContractJsonSerializer(typeof(T), Settings);
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                return (T)serializer.ReadObject(stream)!;
            }
        }
    }
}
