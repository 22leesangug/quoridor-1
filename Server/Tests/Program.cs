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
            CoachTests.Run(log);
            await ServerTests.Run(log);
            Console.WriteLine();
            Console.WriteLine(log.Passed + " passed, " + log.Failed + " failed");
            return log.Failed == 0 ? 0 : 1;
        }
    }
}
