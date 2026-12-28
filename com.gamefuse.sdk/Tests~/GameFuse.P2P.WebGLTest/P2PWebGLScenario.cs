using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GameFuse;
using UnityEngine;

/// <summary>A P2P Multiplayer run for a WebGL build (see run-p2p-webgl-test.mjs): three players in
/// one page play a session with each transport against the local test stack, and the result is
/// written to the browser's console as lines that start with "GFP2P".
///
/// The page's address says where the test stack is:
///   index.html?api=http://localhost:3221&amp;direct=2:token-2&amp;relay=3:token-3</summary>
public class P2PWebGLScenario : MonoBehaviour
{
    private readonly List<GameFuseP2PMultiplayer> clients = new List<GameFuseP2PMultiplayer>();
    private string apiUrl;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Begin()
    {
        var go = new GameObject("P2PWebGLScenario");
        DontDestroyOnLoad(go);
        go.AddComponent<P2PWebGLScenario>();
    }

    private void Update()
    {
        for (int i = 0; i < clients.Count; i++) clients[i].DispatchEvents();
    }

    private async void Start()
    {
        Application.runInBackground = true;
        var query = new Dictionary<string, string>();
        var url = Application.absoluteURL ?? "";
        int at = url.IndexOf('?');
        if (at >= 0)
        {
            foreach (var pair in url.Substring(at + 1).Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq > 0) query[pair.Substring(0, eq)] = Uri.UnescapeDataString(pair.Substring(eq + 1));
            }
        }
        if (!query.TryGetValue("api", out apiUrl))
        {
            Debug.Log("GFP2P-DONE FAIL the page address has no ?api=...");
            return;
        }
        bool allPassed = true;
        foreach (var transport in new[] { "direct", "relay" })
        {
            string game;
            if (!query.TryGetValue(transport, out game)) continue;
            try
            {
                await Play(transport, game.Split(':')[0], game.Split(':')[1]);
                Debug.Log("GFP2P-RESULT " + transport + " PASS");
            }
            catch (Exception error)
            {
                allPassed = false;
                Debug.Log("GFP2P-RESULT " + transport + " FAIL " + error.GetType().Name + ": " + error.Message);
            }
        }
        Debug.Log("GFP2P-DONE " + (allPassed ? "PASS" : "FAIL"));
    }

    private async Task<GameFuseP2PMultiplayer> Guest(string gameId, string gameToken)
    {
        var p2p = new GameFuseP2PMultiplayer(GameFuseP2PMultiplayerUnity.UnityOptions(new GameFuseP2POptions
        {
            GameId = gameId, GameToken = gameToken, ApiUrl = apiUrl,
            Storage = new GameFuseMemoryStorage(),           // each client is its own guest
            IceServers = new List<GameFuseP2PIceServer>(),   // this machine only
            SyncFastMs = 250, SyncOpenMs = 400, SyncIdleMs = 800, // the test stack runs with --p2p-fast
        }));
        clients.Add(p2p);
        await p2p.SignInAsGuest();
        return p2p;
    }

    private static async Task Until(Func<bool> condition, string what, float seconds = 30)
    {
        float limit = Time.realtimeSinceStartup + seconds;
        while (!condition())
        {
            if (Time.realtimeSinceStartup > limit) throw new TimeoutException("waited " + seconds + " s for: " + what);
            await Awaitable.NextFrameAsync();
        }
    }

    private static string Text(object value)
    {
        return GameFuseMultiplayerJson.Serialize(value);
    }

    private static Dictionary<string, object> Map(params object[] keysAndValues)
    {
        var map = new Dictionary<string, object>();
        for (int i = 0; i < keysAndValues.Length; i += 2) map[(string)keysAndValues[i]] = keysAndValues[i + 1];
        return map;
    }

    private async Task Play(string transport, string gameId, string gameToken)
    {
        var a = await (await Guest(gameId, gameToken)).CreateRoom(maxPlayers: 3, options: Map("skin", "a"));
        if (a.Transport != transport) throw new Exception("the transport is " + a.Transport);
        Debug.Log("GFP2P " + transport + ": the host is in, code " + a.Code);
        var b = await (await Guest(gameId, gameToken)).JoinRoom(a.Code, Map("skin", "b"));
        var c = await (await Guest(gameId, gameToken)).JoinRoom(a.Code, Map("skin", "c"));
        var all = new[] { a, b, c };
        var heard = new Dictionary<GameFuseP2PSession, List<string>>();
        var closed = new Dictionary<GameFuseP2PSession, string>();
        foreach (var session in all)
        {
            var mine = new List<string>();
            heard[session] = mine;
            session.OnMessage((type, data, from) => mine.Add(type + "|" + Text(data) + "|" + from.Id));
            session.OnClosed((reason, detail) => closed[session] = reason);
        }
        foreach (var session in all)
        {
            await Until(() => session.Players.Count == 3 && session.Players.All(p => p.Connected), "three connected players");
            await Until(() => session.Round != null && session.Round.GameRoundIds.Count == 3, "the round with three players");
        }
        if (!a.IsHost || b.IsHost || c.IsHost || b.Host.Id != a.Me.Id) throw new Exception("the first player should be the host");
        Debug.Log("GFP2P " + transport + ": three players connected");

        b.Send("up", Map("x", 1));
        a.Broadcast("all", 2);
        c.SendTo(b.Me.Id, "psst", 3);
        c.Broadcast("mine", 4);
        await Until(() => heard[a].Contains("up|{\"x\":1}|" + b.Me.Id) && heard[a].Contains("mine|4|" + c.Me.Id), "the host hears Send and a client's Broadcast");
        await Until(() => heard[b].Contains("all|2|" + a.Me.Id) && heard[b].Contains("psst|3|" + c.Me.Id) && heard[b].Contains("mine|4|" + c.Me.Id), "client b hears Broadcast and SendTo");
        await Until(() => heard[c].Contains("all|2|" + a.Me.Id), "client c hears the host's Broadcast");
        if (heard[c].Any(m => m.StartsWith("psst") || m.StartsWith("mine"))) throw new Exception("client c heard what was not for it");

        a.SetState(Map("score", Map("red", 1, "blue", 2), "items", new List<object> { 1L, 2L }, "phase", "warmup"));
        a.UpdateState(Map("score", Map("red", 5), "phase", null, "items", new List<object> { 9L }));
        var big = new string('x', 40 * 1024);
        a.UpdateState(Map("big", big));
        foreach (var session in all)
        {
            await Until(() => session.State.ContainsKey("big") && Text(session.State["score"]).Contains("\"red\":5") && Text(session.State["score"]).Contains("\"blue\":2")
                && Text(session.State["items"]) == "[9]" && !session.State.ContainsKey("phase") && ((string)session.State["big"]).Length == big.Length, "the state with a 40 KB value");
        }
        Debug.Log("GFP2P " + transport + ": messages and state arrived");

        a.Leave();
        await Until(() => b.IsHost && c.Host != null && c.Host.Id == b.Me.Id && !c.IsReconnecting, "the next seat is the host");
        await Until(() => c.Players.Count == 2 && c.Players.All(p => p.Connected), "the other client is connected to the new host");
        if (Text(b.State["items"]) != "[9]") throw new Exception("the new host lost the state");
        b.UpdateState(Map("big", null, "turn", 2));
        await Until(() => !c.State.ContainsKey("big") && Text(c.State["turn"]) == "2", "the client follows the new host's state");
        c.Send("ping", 1);
        await Until(() => heard[b].Contains("ping|1|" + c.Me.Id), "the new host hears the client");
        Debug.Log("GFP2P " + transport + ": host change done");

        await b.End(new List<GameFuseP2PResult> { new GameFuseP2PResult(b.Me.Id, score: 3, place: 1), new GameFuseP2PResult(c.Me.Id, score: 1, place: 2) });
        await Until(() => closed.ContainsKey(b) && closed.ContainsKey(c), "everyone is closed");
        if (closed[a] != "left" || closed[b] != "ended" || closed[c] != "ended") throw new Exception("closed with " + closed[a] + ", " + closed[b] + ", " + closed[c]);
    }
}
