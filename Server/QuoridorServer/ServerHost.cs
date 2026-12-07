using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QuoridorOnline;

namespace QuoridorServer
{
    // 웹소켓 접속을 받아 Hub 에 넘긴다. 한 접속 = 받는 루프 하나 + 보내는 루프 하나.
    public sealed class ServerHost : IAsyncDisposable
    {
        public const int MaxConnectionsPerIp = 20;
        public const int TickMs = 200;

        public static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            IncludeFields = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public int Port { get; private set; }
        public Hub Hub { get; private set; }

        private WebApplication app;
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly ConcurrentDictionary<string, int> perIp = new ConcurrentDictionary<string, int>();
        private Task tickTask;

        public static async Task<ServerHost> StartAsync(int port, Hub hub, bool log)
        {
            ServerHost host = new ServerHost();
            host.Hub = hub;
            if (log) hub.Log = s => Console.WriteLine(DateTime.Now.ToString("HH:mm:ss") + "  " + s);

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            builder.Logging.AddSimpleConsole();
            builder.WebHost.UseUrls("http://0.0.0.0:" + port);

            WebApplication app = builder.Build();
            app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });

            app.MapGet("/", () => "Quoridor online server: " + hub.RoomCount + " rooms, " + hub.ClientCount + " connections");
            app.MapGet("/healthz", () => "ok");
            app.Map(Net.WebSocketPath, host.Accept);

            await app.StartAsync();
            host.app = app;

            // port 0 이면 운영체제가 고른 포트를 읽는다 (테스트)
            string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.First();
            host.Port = new Uri(address.Replace("0.0.0.0", "localhost")).Port;

            host.tickTask = host.TickLoop();
            return host;
        }

        async Task TickLoop()
        {
            try
            {
                using PeriodicTimer timer = new PeriodicTimer(TimeSpan.FromMilliseconds(TickMs));
                while (await timer.WaitForNextTickAsync(stop.Token)) Hub.Tick();
            }
            catch (OperationCanceledException) { }
        }

        async Task Accept(HttpContext context)
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = 400;
                await context.Response.WriteAsync("WebSocket only");
                return;
            }

            string ip = ClientIp(context);
            if (perIp.AddOrUpdate(ip, 1, (k, v) => v + 1) > MaxConnectionsPerIp)
            {
                perIp.AddOrUpdate(ip, 0, (k, v) => v - 1);
                context.Response.StatusCode = 429;
                return;
            }

            try
            {
                using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();
                await Serve(socket, ip);
            }
            finally
            {
                perIp.AddOrUpdate(ip, 0, (k, v) => v - 1);
            }
        }

        async Task Serve(WebSocket socket, string ip)
        {
            Channel<string> outbox = Channel.CreateBounded<string>(new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropOldest });
            using CancellationTokenSource closed = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);

            Client client = new Client();
            client.Ip = ip;
            client.Send = m => outbox.Writer.TryWrite(JsonSerializer.Serialize(m, Json));
            client.Close = () => closed.Cancel();
            Hub.Connect(client);

            Task sender = Task.Run(async () =>
            {
                try
                {
                    await foreach (string text in outbox.Reader.ReadAllAsync(closed.Token))
                        await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, closed.Token);
                }
                catch (Exception) { }
            });

            try
            {
                byte[] buffer = new byte[Net.MaxMessageBytes];
                while (socket.State == WebSocketState.Open && !closed.IsCancellationRequested)
                {
                    int length = 0;
                    WebSocketReceiveResult result;
                    bool tooBig = false;
                    do
                    {
                        result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), closed.Token);
                        length += result.Count;
                        if (!result.EndOfMessage && length >= buffer.Length) { tooBig = true; break; }
                    }
                    while (!result.EndOfMessage);

                    if (tooBig || result.MessageType == WebSocketMessageType.Close) break;
                    if (result.MessageType != WebSocketMessageType.Text) continue;

                    NetMessage msg;
                    try { msg = JsonSerializer.Deserialize<NetMessage>(new ReadOnlySpan<byte>(buffer, 0, length), Json); }
                    catch (JsonException) { continue; } // 해석할 수 없는 메시지는 버린다
                    Hub.Receive(client, msg);
                }
            }
            catch (Exception) { }
            finally
            {
                Hub.Disconnect(client);
                outbox.Writer.TryComplete();
                closed.Cancel();
                try { await sender; } catch (Exception) { }
                try
                {
                    if (socket.State == WebSocketState.Open || socket.State == WebSocketState.CloseReceived)
                    {
                        using CancellationTokenSource timeout = new CancellationTokenSource(1000);
                        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
                    }
                }
                catch (Exception) { }
            }
        }

        // 터널(cloudflared 등) 뒤에 있으면 실제 접속자의 주소는 헤더에 들어 있다
        static string ClientIp(HttpContext context)
        {
            IPAddress remote = context.Connection.RemoteIpAddress;
            if (remote != null && IPAddress.IsLoopback(remote))
            {
                string forwarded = context.Request.Headers["CF-Connecting-IP"].FirstOrDefault()
                                   ?? context.Request.Headers["X-Forwarded-For"].FirstOrDefault();
                if (!string.IsNullOrEmpty(forwarded)) return forwarded.Split(',')[0].Trim();
            }
            return remote != null ? remote.ToString() : "unknown";
        }

        public static List<string> LocalAddresses()
        {
            List<string> result = new List<string>();
            try
            {
                foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (UnicastIPAddressInformation a in nic.GetIPProperties().UnicastAddresses)
                        if (a.Address.AddressFamily == AddressFamily.InterNetwork) result.Add(a.Address.ToString());
                }
            }
            catch (Exception) { }
            return result;
        }

        public Task WaitForShutdownAsync()
        {
            return app.WaitForShutdownAsync();
        }

        public async ValueTask DisposeAsync()
        {
            stop.Cancel();
            if (tickTask != null) { try { await tickTask; } catch (Exception) { } }
            if (app != null)
            {
                try
                {
                    using CancellationTokenSource timeout = new CancellationTokenSource(2000);
                    await app.StopAsync(timeout.Token);
                }
                catch (Exception) { }
                await app.DisposeAsync();
            }
            stop.Dispose();
        }
    }
}
