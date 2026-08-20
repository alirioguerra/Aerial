using System;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace Aerial
{
    static class NetworkBootstrap
    {
        public static void Configure()
        {
            ServicePointManager.Expect100Continue = false;
            ServicePointManager.CheckCertificateRevocationList = false;
            ServicePointManager.DefaultConnectionLimit = 10;
            ServicePointManager.SecurityProtocol =
                (SecurityProtocolType)3072 |
                (SecurityProtocolType)768 |
                SecurityProtocolType.Tls;
            ServicePointManager.ServerCertificateValidationCallback = ValidateServerCertificate;
        }

        private static bool ValidateServerCertificate(
            object sender,
            X509Certificate certificate,
            X509Chain chain,
            SslPolicyErrors sslPolicyErrors)
        {
            if (sslPolicyErrors == SslPolicyErrors.None)
                return true;

            string host = GetRequestHost(sender);
            if (string.IsNullOrEmpty(host))
                return false;

            return host.EndsWith(".apple.com", StringComparison.OrdinalIgnoreCase)
                || host.Equals("apple.com", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".cdn-apple.com", StringComparison.OrdinalIgnoreCase);
        }

        private static string GetRequestHost(object sender)
        {
            var request = sender as HttpWebRequest;
            if (request != null && request.RequestUri != null)
                return request.RequestUri.Host;
            return null;
        }
    }
}
