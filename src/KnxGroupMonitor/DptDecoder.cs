using System;
using System.Globalization;

namespace KnxGroupMonitor
{
    internal static class DptDecoder
    {
        public static string Decode(string dpt, string payload)
        {
            byte[] bytes = Parse(payload);
            if (bytes.Length == 0) return "";
            try
            {
                if (dpt.StartsWith("1."))
                {
                    return (bytes[bytes.Length - 1] & 1) == 1 ? "ON / 1" : "OFF / 0";
                }
                if (dpt.StartsWith("5.001") && bytes.Length >= 1)
                {
                    int raw = bytes[bytes.Length - 1] & 0xff;
                    return String.Format(CultureInfo.InvariantCulture, "{0}% (raw {1})",
                        Math.Round(raw * 100.0 / 255.0), raw);
                }
                if (dpt.StartsWith("17.") && bytes.Length >= 1)
                {
                    int scene = bytes[bytes.Length - 1] & 0x3f;
                    return String.Format(CultureInfo.InvariantCulture,
                        "Scene {0} (raw {1})", scene + 1, scene);
                }
                if (dpt.StartsWith("18.") && bytes.Length >= 1)
                {
                    int raw = bytes[bytes.Length - 1] & 0xff;
                    int scene = raw & 0x3f;
                    string action = (raw & 0x80) != 0 ? "Learn/Store" : "Recall";
                    return String.Format(CultureInfo.InvariantCulture,
                        "{0} scene {1} (raw {2})", action, scene + 1, raw);
                }
                if (dpt.StartsWith("5.") && bytes.Length >= 1)
                {
                    return (bytes[bytes.Length - 1] & 0xff).ToString(CultureInfo.InvariantCulture);
                }
                if (dpt.StartsWith("7.") && bytes.Length >= 2)
                {
                    ushort value = (ushort)(((bytes[bytes.Length - 2] & 0xff) << 8)
                        | (bytes[bytes.Length - 1] & 0xff));
                    return value.ToString(CultureInfo.InvariantCulture);
                }
                if (dpt.StartsWith("8.") && bytes.Length >= 2)
                {
                    short value = (short)(((bytes[bytes.Length - 2] & 0xff) << 8)
                        | (bytes[bytes.Length - 1] & 0xff));
                    return value.ToString(CultureInfo.InvariantCulture);
                }
                if (dpt.StartsWith("9.") && bytes.Length >= 2)
                {
                    ushort raw = (ushort)(((bytes[bytes.Length - 2] & 0xff) << 8)
                        | (bytes[bytes.Length - 1] & 0xff));
                    int sign = (raw & 0x8000) == 0 ? 1 : -1;
                    int exponent = (raw >> 11) & 0x0f;
                    int mantissa = raw & 0x07ff;
                    if (sign < 0) mantissa = -(mantissa ^ 0x07ff) - 1;
                    double value = 0.01 * mantissa * Math.Pow(2, exponent);
                    return value.ToString("0.###", CultureInfo.InvariantCulture);
                }
                if (dpt.StartsWith("20.") && bytes.Length >= 1)
                {
                    return bytes[bytes.Length - 1].ToString(CultureInfo.InvariantCulture);
                }
            }
            catch (Exception)
            {
            }
            return "原始: " + payload;
        }

        private static byte[] Parse(string payload)
        {
            if (String.IsNullOrWhiteSpace(payload)) return new byte[0];
            string[] parts = payload.Trim().Split(' ');
            byte[] bytes = new byte[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                byte value;
                if (!Byte.TryParse(parts[i], NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture, out value))
                {
                    return new byte[0];
                }
                bytes[i] = value;
            }
            return bytes;
        }
    }
}
