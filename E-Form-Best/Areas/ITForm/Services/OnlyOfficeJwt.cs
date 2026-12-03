using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace E_Form_Best.Areas.ITForm.Services
{
    /// <summary>
    /// JWT HS256 tối giản cho OnlyOffice Docs (không thêm NuGet): ký cấu hình trình soạn và xác thực lời gọi callback.
    /// Secret dùng chung với OnlyOffice (services.CoAuthoring.secret), lấy từ .env OnlyOffice__JwtSecret — không ra client.
    /// </summary>
    public static class OnlyOfficeJwt
    {
        private static readonly JsonSerializerOptions JsonOpt = new() { PropertyNamingPolicy = null };

        private static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private static byte[] TuB64Url(string s)
        {
            s = s.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
        }

        private static byte[] Hmac(string secret, string noiDung)
        {
            using var h = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            return h.ComputeHash(Encoding.UTF8.GetBytes(noiDung));
        }

        public static string Ky(string secret, object payload)
        {
            var dau = B64Url(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}"));
            var than = B64Url(JsonSerializer.SerializeToUtf8Bytes(payload, JsonOpt));
            return $"{dau}.{than}.{B64Url(Hmac(secret, dau + "." + than))}";
        }

        /// <summary>Trả payload nếu chữ ký đúng HS256 và chưa hết hạn (exp nếu có); sai thì null.</summary>
        public static JsonElement? XacThuc(string secret, string? token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            var p = token.Trim().Split('.');
            if (p.Length != 3) return null;
            try
            {
                using var dau = JsonDocument.Parse(TuB64Url(p[0]));
                if (!dau.RootElement.TryGetProperty("alg", out var alg) || alg.GetString() != "HS256") return null;
                if (!CryptographicOperations.FixedTimeEquals(TuB64Url(p[2]), Hmac(secret, p[0] + "." + p[1]))) return null;
                var than = JsonDocument.Parse(TuB64Url(p[1])).RootElement.Clone();
                if (than.TryGetProperty("exp", out var exp) && exp.TryGetInt64(out var giay)
                    && DateTimeOffset.FromUnixTimeSeconds(giay) < DateTimeOffset.UtcNow.AddMinutes(-2)) return null;
                return than;
            }
            catch (FormatException) { return null; }
            catch (JsonException) { return null; }
        }

        /// <summary>Chữ ký ngắn gắn vào URL tải file/callback: OnlyOffice gọi không có cookie, chỉ ai có secret mới tạo được.</summary>
        public static string KyUrl(string secret, string noiDung) => B64Url(Hmac(secret, "url|" + noiDung));

        public static bool DungKyUrl(string secret, string noiDung, string? ky) =>
            !string.IsNullOrEmpty(ky) && CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(ky), Encoding.ASCII.GetBytes(KyUrl(secret, noiDung)));
    }
}
