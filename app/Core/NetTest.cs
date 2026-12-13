// Тест сети: пинг, разброс (джиттер) и потери до роутера, первого узла провайдера и интернета.
// Показывает, где появляются лаги: дома (Wi-Fi, роутер), у провайдера или дальше по маршруту.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace TuneKit
{
    public class NetTarget
    {
        public string Name, Host;
        public IPAddress Ip;
        public List<double> Rtt = new List<double>();
        public int Sent, Lost;
        public double LossPct { get { return Sent == 0 ? double.NaN : 100.0 * Lost / Sent; } }
        public double Avg { get { return Rtt.Count == 0 ? double.NaN : Rtt.Average(); } }
        public double Max { get { return Rtt.Count == 0 ? double.NaN : Rtt.Max(); } }
        /// <summary>Разброс: среднее изменение пинга между соседними ответами (как в RFC 3550).</summary>
        public double Jitter
        {
            get
            {
                if (Rtt.Count < 2) return double.NaN;
                double s = 0; for (int i = 1; i < Rtt.Count; i++) s += Math.Abs(Rtt[i] - Rtt[i - 1]);
                return s / (Rtt.Count - 1);
            }
        }
    }

    public static class NetTest
    {
        static bool IsPrivate(IPAddress a)
        {
            if (a == null || a.AddressFamily != AddressFamily.InterNetwork) return true;
            byte[] b = a.GetAddressBytes();
            return b[0] == 10 || b[0] == 127 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127) || (b[0] == 169 && b[1] == 254);   // 100.64/10 — сеть провайдера (CGNAT)
        }

        public static IPAddress Gateway()
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel))
                foreach (var g in n.GetIPProperties().GatewayAddresses)
                    if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) return g.Address;
            return null;
        }

        /// <summary>Первый узел за домашней сетью (по маршруту до 1.1.1.1). null — узлы не отвечают.</summary>
        public static IPAddress FirstIspHop(IPAddress gw)
        {
            var dst = IPAddress.Parse("1.1.1.1");
            using (var p = new Ping())
                for (int ttl = 1; ttl <= 6; ttl++)
                {
                    try
                    {
                        var r = p.Send(dst, 1000, new byte[32], new PingOptions(ttl, true));
                        if (r.Status == IPStatus.TtlExpired || r.Status == IPStatus.Success)
                        {
                            if (r.Address == null || r.Address.Equals(gw)) continue;
                            if (r.Status == IPStatus.Success) return null;
                            return r.Address;   // первый узел после роутера (может быть и серым адресом провайдера)
                        }
                    }
                    catch { }
                }
            return null;
        }

        /// <summary>Пингует все цели одновременно seconds секунд, запрос каждые intervalMs (неотвечающий узел не затягивает тест).</summary>
        public static List<NetTarget> Run(string custom, int seconds, int intervalMs, Action<string> progress)
        {
            var T = new List<NetTarget>();
            var gw = Gateway();
            if (gw != null) T.Add(new NetTarget { Name = Loc.T("Роутер"), Host = gw.ToString(), Ip = gw });
            progress(Loc.T("ищу узел провайдера…"));
            var isp = FirstIspHop(gw);
            if (isp != null) T.Add(new NetTarget { Name = Loc.T("Провайдер (первый узел)"), Host = isp.ToString(), Ip = isp });
            T.Add(new NetTarget { Name = "Cloudflare", Host = "1.1.1.1", Ip = IPAddress.Parse("1.1.1.1") });
            T.Add(new NetTarget { Name = "Google DNS", Host = "8.8.8.8", Ip = IPAddress.Parse("8.8.8.8") });
            if (!string.IsNullOrWhiteSpace(custom))
            {
                custom = custom.Trim();
                IPAddress ip;
                if (!IPAddress.TryParse(custom, out ip))
                    try { ip = Dns.GetHostAddresses(custom).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork); } catch { ip = null; }
                if (ip != null) T.Add(new NetTarget { Name = Loc.T("Ваш адрес"), Host = custom, Ip = ip });
                else progress(Loc.T("адрес не найден: ") + custom);
            }
            var until = DateTime.UtcNow.AddSeconds(seconds);
            var jobs = T.Select(t => Task.Run(() =>
            {
                using (var p = new Ping())
                    while (DateTime.UtcNow < until)
                    {
                        var start = DateTime.UtcNow;
                        t.Sent++;
                        try
                        {
                            var r = p.Send(t.Ip, 900, new byte[32]);
                            if (r.Status == IPStatus.Success) lock (t.Rtt) t.Rtt.Add(r.RoundtripTime); else t.Lost++;
                        }
                        catch { t.Lost++; }
                        int wait = intervalMs - (int)(DateTime.UtcNow - start).TotalMilliseconds;
                        if (wait > 0) System.Threading.Thread.Sleep(wait);
                    }
            })).ToArray();
            for (int s = 0; !Task.WaitAll(jobs, 1000); s++) progress(Loc.F("пингую… {0} из ~{1} с", Math.Min(s + 1, seconds), seconds));
            return T;
        }

        static string N(double v, string f = "0") { return double.IsNaN(v) ? "—" : v.ToString(f, Loc.Culture); }

        public static string Format(List<NetTarget> T)
        {
            var sb = new StringBuilder();
            sb.AppendLine(Loc.T("Сеть — пинг, разброс и потери (") + DateTime.Now.ToString("HH:mm") + ")");
            foreach (var t in T)
                sb.AppendLine(string.Format("  {0,-26} {1,-16} " + Loc.T("пинг") + " {2,5} " + Loc.T("мс") + " (" + Loc.T("макс.") + " {3})   " + Loc.T("разброс") + " {4,4} " + Loc.T("мс") + "   " + Loc.T("потери") + " {5}%",
                    t.Name, t.Host, N(t.Avg), N(t.Max), N(t.Jitter, "0.0"), N(t.LossPct)));
            sb.AppendLine();
            foreach (string line in Verdict(T)) sb.AppendLine("• " + line);
            return sb.ToString();
        }

        /// <summary>Вывод простыми словами: где проблема.</summary>
        public static List<string> Verdict(List<NetTarget> T)
        {
            var V = new List<string>();
            var router = T.FirstOrDefault(t => t.Name == Loc.T("Роутер"));
            var isp = T.FirstOrDefault(t => t.Name == Loc.T("Провайдер (первый узел)"));
            var net = T.Where(t => t.Host == "1.1.1.1" || t.Host == "8.8.8.8").ToList();
            Func<NetTarget, bool> badT = t => t != null && t.Sent > 0 && (t.LossPct >= 2 || t.Jitter >= 10 || t.Rtt.Count == 0);
            bool rBad = badT(router), nBad = net.Count > 0 && net.All(t => badT(t));
            if (router == null) V.Add(Loc.T("Роутер не найден — нет основного шлюза (нет сети или подключение через VPN)."));
            else if (router.Rtt.Count == 0) V.Add(Loc.T("Роутер не отвечает на ping (бывает, что это запрещено в его настройках) — оценка домашней сети невозможна."));
            else if (rBad || router.Avg > 5)
                V.Add(Loc.T("Проблема дома: до роутера пинг или разброс высокие, либо есть потери. Обычно виноват Wi-Fi — подключите ПК кабелем или перейдите на 5 ГГц, ближе к роутеру."));
            else V.Add(Loc.T("Домашняя сеть в порядке: до роутера пинг низкий, потерь нет."));
            if (isp != null && !rBad)
            {
                if (isp.Rtt.Count == 0) V.Add(Loc.T("Узел провайдера не отвечает на ping — это нормально, если до интернета потерь нет."));
                else if (badT(isp) && nBad) V.Add(Loc.T("Потери или скачки начинаются у провайдера — обратитесь в его поддержку, приложите эти цифры."));
            }
            if (net.Count > 0)
            {
                if (nBad && !rBad) V.Add(Loc.T("До интернета есть потери или большой разброс — для онлайн-игр это заметные лаги и «телепорты»."));
                else if (!nBad) V.Add(Loc.F("До интернета: пинг ~{0} мс, разброс {1} мс — для онлайн-игр нормально.", N(net.Average(t => double.IsNaN(t.Avg) ? 0 : t.Avg)), N(net.Max(t => double.IsNaN(t.Jitter) ? 0 : t.Jitter), "0.0")));
            }
            var cust = T.FirstOrDefault(t => t.Name == Loc.T("Ваш адрес"));
            if (cust != null && cust.Sent > 0)
                V.Add(cust.Rtt.Count == 0 ? Loc.T("Ваш адрес не отвечает на ping (многие игровые серверы это блокируют) — смотрите на остальные строки.")
                    : Loc.F("Ваш адрес: пинг ~{0} мс, потери {1}%.", N(cust.Avg), N(cust.LossPct)));
            return V;
        }
    }
}
