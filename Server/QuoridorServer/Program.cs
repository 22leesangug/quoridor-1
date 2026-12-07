using System;
using System.Threading.Tasks;

namespace QuoridorServer
{
    public static class Program
    {
        // dotnet run [-- port]   (or the PORT / QUORIDOR_PORT environment variable)
        public static async Task Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            int port = QuoridorOnline.Net.DefaultPort;
            string env = Environment.GetEnvironmentVariable("QUORIDOR_PORT") ?? Environment.GetEnvironmentVariable("PORT");
            if (args.Length > 0) env = args[0];
            if (!string.IsNullOrEmpty(env) && int.TryParse(env, out int parsed) && parsed > 0 && parsed < 65536) port = parsed;

            await using ServerHost host = await ServerHost.StartAsync(port, new Hub(new SystemClock()), log: true);

            Console.WriteLine("쿼리도 온라인 서버가 켜졌습니다.");
            Console.WriteLine("  이 PC에서 접속:        ws://localhost:" + port + QuoridorOnline.Net.WebSocketPath);
            foreach (string ip in ServerHost.LocalAddresses())
                Console.WriteLine("  같은 네트워크에서 접속: ws://" + ip + ":" + port + QuoridorOnline.Net.WebSocketPath);
            Console.WriteLine("게임의 온라인 화면 '서버 주소' 칸에 위 주소를 넣으세요. 끄려면 Ctrl+C.");

            await host.WaitForShutdownAsync();
        }
    }
}
