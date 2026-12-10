using System;
using System.Threading.Tasks;

namespace QuoridorTests
{
    class TestLog
    {
        public int Passed, Failed;
        public void Check(string name, bool ok, string detail = "")
        {
            if (ok) Passed++; else Failed++;
            Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + (string.IsNullOrEmpty(detail) ? "" : "  -- " + detail));
        }
    }

    static class Program
    {
        static async Task<int> Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            TestLog log = new TestLog();

            // dotnet run -c Release -- --remote ws://주소:5300/ws
            // 이미 떠 있는 서버(배포된 서버)에 실제 클라이언트처럼 접속해 방 만들기, 참가, 대전을 해 본다.
            if (args.Length >= 2 && args[0] == "--remote")
            {
                Console.WriteLine("원격 서버 시험: " + args[1]);
                TestClient.RemoteUrl = args[1];
                await ServerTests.RunRemote(log);
                Console.WriteLine();
                Console.WriteLine(log.Passed + " passed, " + log.Failed + " failed");
                return log.Failed == 0 ? 0 : 1;
            }

            CoachTests.Run(log);
            await ServerTests.Run(log);
            Console.WriteLine();
            Console.WriteLine(log.Passed + " passed, " + log.Failed + " failed");
            return log.Failed == 0 ? 0 : 1;
        }
    }
}
