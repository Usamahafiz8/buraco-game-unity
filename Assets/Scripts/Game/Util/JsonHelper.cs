namespace Game.Util
{
    /// <summary>
    /// Utilities for handling the server's response envelope:
    ///   { "success": true, "data": { ... }, "timestamp": "..." }
    /// JsonUtility reads only top-level fields, so we must extract "data" first.
    /// </summary>
    public static class JsonHelper
    {
        /// <summary>
        /// Extracts the value of "data": from an envelope JSON string.
        /// Returns the original string unchanged if no "data" key is found.
        ///
        /// Examples:
        ///   {"success":true,"data":{"id":"abc"}}  →  {"id":"abc"}
        ///   {"success":true,"data":[{...},{...}]} →  [{...},{...}]
        ///   {"id":"abc"}                          →  {"id":"abc"}   (no wrapper)
        /// </summary>
        public static string UnwrapData(string json)
        {
            if (string.IsNullOrEmpty(json)) return json;

            const string key = "\"data\":";
            int keyIdx = json.IndexOf(key, System.StringComparison.Ordinal);
            if (keyIdx < 0) return json;

            int valueStart = keyIdx + key.Length;
            while (valueStart < json.Length && char.IsWhiteSpace(json[valueStart]))
                valueStart++;

            if (valueStart >= json.Length) return json;

            char openChar = json[valueStart];
            if (openChar != '{' && openChar != '[') return json;

            char closeChar = openChar == '{' ? '}' : ']';
            int depth    = 0;
            bool inStr   = false;

            for (int i = valueStart; i < json.Length; i++)
            {
                char c = json[i];
                if (c == '"' && (i == 0 || json[i - 1] != '\\')) inStr = !inStr;
                if (inStr) continue;

                if (c == openChar)  depth++;
                else if (c == closeChar) { depth--; if (depth == 0) return json.Substring(valueStart, i - valueStart + 1); }
            }

            return json;
        }

        /// <summary>
        /// Wraps a JSON array string so JsonUtility can parse it.
        /// JsonUtility cannot deserialize root arrays — it needs an object wrapper.
        ///   [1,2,3]  →  {"items":[1,2,3]}
        /// </summary>
        public static string WrapArray(string json, string fieldName = "items")
        {
            if (string.IsNullOrEmpty(json)) return json;
            var trimmed = json.TrimStart();
            if (!trimmed.StartsWith("[")) return json;
            return $"{{\"{fieldName}\":{json}}}";
        }
    }
}
