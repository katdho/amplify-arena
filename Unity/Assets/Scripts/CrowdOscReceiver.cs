using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using Debug = UnityEngine.Debug;

public class CrowdOscReceiver : MonoBehaviour
{
    [Header("Network")]
    public int port = 7000;

    [Header("Test mode")]
    [Tooltip("If no OSC packets arrive, generate fake crowd data so the arena still moves.")]
    public bool simulateWhenNoOsc = true;
    public float oscTimeoutSeconds = 2f;

    [Header("Latest values (0-1) - watch these in the Inspector")]
    public float low;
    public float mid;
    public float high;
    public float level;
    public float peak;
    public float mood = 0.5f;
    public bool receivingOsc;

    readonly ConcurrentDictionary<string, float> values = new ConcurrentDictionary<string, float>();
    static readonly Stopwatch clock = Stopwatch.StartNew();

    UdpClient client;
    Thread thread;
    volatile bool running;
    long lastPacketMs = -1;

    float simPeak;
    float nextSimPeak = 3f;

    public bool Has(string address) => values.ContainsKey(address);

    public float Get(string address, float fallback = 0f)
    {
        return values.TryGetValue(address, out var v) ? v : fallback;
    }

    void OnEnable() { StartListening(); }
    void OnDisable() { StopListening(); }

    void Update()
    {
        long last = Interlocked.Read(ref lastPacketMs);
        receivingOsc = last >= 0 && (clock.ElapsedMilliseconds - last) < oscTimeoutSeconds * 1000f;

        if (!receivingOsc && simulateWhenNoOsc) Simulate();

        low = Get("/crowd/low");
        mid = Get("/crowd/mid");
        high = Get("/crowd/high");
        level = Get("/crowd/level");
        peak = Get("/crowd/peak");
        mood = Get("/crowd/mood", 0.5f);
    }

    void StartListening()
    {
        StopListening();
        try
        {
            client = new UdpClient();
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            client.Client.Bind(new IPEndPoint(IPAddress.Any, port));
            running = true;
            thread = new Thread(ListenLoop) { IsBackground = true, Name = "Amplify OSC" };
            thread.Start();
            Debug.Log("[Amplify] Listening for OSC on UDP port " + port);
        }
        catch (Exception e)
        {
            running = false;
            Debug.LogWarning("[Amplify] Could not open UDP port " + port + ": " + e.Message);
        }
    }

    void StopListening()
    {
        running = false;
        try { if (client != null) client.Close(); } catch { }
        client = null;
        thread = null;
    }

    void ListenLoop()
    {
        var c = client;
        var ep = new IPEndPoint(IPAddress.Any, 0);
        while (running && c != null)
        {
            try
            {
                byte[] data = c.Receive(ref ep);
                ParsePacket(data, 0, data.Length);
            }
            catch (SocketException)
            {
                if (!running) break;
                Thread.Sleep(2);
            }
            catch (ObjectDisposedException) { break; }
            catch (Exception e)
            {
                Debug.LogWarning("[Amplify] OSC parse error: " + e.Message);
            }
        }
    }

    void ParsePacket(byte[] d, int start, int end)
    {
        if (end - start < 4) return;

        if (d[start] == (byte)'#')
        {
            int pos = start + 16;
            while (pos + 4 <= end)
            {
                int size = ReadInt(d, pos);
                pos += 4;
                if (size <= 0 || pos + size > end) break;
                ParsePacket(d, pos, pos + size);
                pos += size;
            }
        }
        else
        {
            ParseMessage(d, start, end);
        }
    }

    void ParseMessage(byte[] d, int start, int end)
    {
        int pos = ReadPaddedString(d, start, end, out string address);
        if (pos >= end) return;                                  
        pos = ReadPaddedString(d, pos, end, out string tags);
        if (tags.Length == 0 || tags[0] != ',') return;

        bool stored = false;
        for (int i = 1; i < tags.Length; i++)
        {
            switch (tags[i])
            {
                case 'f':
                    {
                        if (pos + 4 > end) return;
                        float f = BitConverter.Int32BitsToSingle(ReadInt(d, pos));
                        pos += 4;
                        if (!stored) { Store(address, f); stored = true; }
                        break;
                    }
                case 'i':
                    {
                        if (pos + 4 > end) return;
                        float f = ReadInt(d, pos);
                        pos += 4;
                        if (!stored) { Store(address, f); stored = true; }
                        break;
                    }
                case 'd':
                    {
                        if (pos + 8 > end) return;
                        long bits = ((long)(uint)ReadInt(d, pos) << 32) | (uint)ReadInt(d, pos + 4);
                        float f = (float)BitConverter.Int64BitsToDouble(bits);
                        pos += 8;
                        if (!stored) { Store(address, f); stored = true; }
                        break;
                    }
                case 'h':
                case 't':
                    pos += 8; break;
                case 's':
                    pos = ReadPaddedString(d, pos, end, out _); break;
                case 'T':
                case 'F':
                case 'N':
                case 'I':
                    break;                                      
                default:
                    return;                                   
            }
        }
    }

    void Store(string address, float v)
    {
        if (!address.StartsWith("/")) address = "/" + address;   
        values[address] = v;
        Interlocked.Exchange(ref lastPacketMs, clock.ElapsedMilliseconds);
    }

    static int ReadInt(byte[] d, int p)
    {
        return (d[p] << 24) | (d[p + 1] << 16) | (d[p + 2] << 8) | d[p + 3];   
    }

    static int ReadPaddedString(byte[] d, int pos, int end, out string s)
    {
        int i = pos;
        while (i < end && d[i] != 0) i++;
        s = Encoding.ASCII.GetString(d, pos, i - pos);
        return Math.Min(end, pos + ((i - pos + 4) & ~3));
    }

    // ------------------------------------------------------------------ offline simulation
    // Runs the same automatic show as TouchDesigner (Auto Breaks + Demo Timing) so the arena, screens,
    // HUD and cameras all work without it: match from 5:00 for 15 s, BREAK IN 12 s, CHALLENGE 48 s,
    // AMBIENT 10 s, COUNTDOWN 20 s, RETURN 6 s, rest of the match 45 s, then a new match from 5:00.
    const float SimLive = 15f, SimIntro = 12f, SimChallenge = 48f, SimAmbient = 10f, SimCountdown = 20f,
                SimFlood = 3f, SimFade = 3f, SimRest = 45f, SimMatchStart = 300f;
    readonly float[] simScore = new float[4];
    readonly float[] simLive = new float[4];
    readonly float[] simLv = new float[4];
    int simWinner = -1;
    int simLastStage = -1;
    int simLastCount = 99;

    void Simulate()
    {
        float t = Time.time;
        float dt = Time.deltaTime;

        float cycle = SimLive + SimIntro + SimChallenge + SimAmbient + SimCountdown + SimFlood + SimFade + SimRest;
        float e = Mathf.Repeat(t, cycle) - SimLive;          // seconds since the commercial-in cue (<0 = LIVE)
        float dur = SimIntro + SimChallenge + SimAmbient + SimCountdown;
        float retEnd = dur + SimFlood + SimFade;
        int stage; float gain, flood = 0f, unify = 0f, remaining = 0f;
        // match clock: runs before and after the break, frozen during it
        float matchT = SimMatchStart + (e < 0f ? e + SimLive : SimLive + Mathf.Max(0f, e - retEnd));
        float phRem, phLen;
        if (e < 0f) { phLen = SimLive; phRem = -e; }
        else if (e < SimIntro) { phLen = SimIntro; phRem = SimIntro - e; }
        else if (e < SimIntro + SimChallenge) { phLen = SimChallenge; phRem = SimIntro + SimChallenge - e; }
        else if (e < dur - SimCountdown) { phLen = SimAmbient; phRem = dur - SimCountdown - e; }
        else if (e < dur) { phLen = SimCountdown; phRem = dur - e; }
        else if (e < retEnd) { phLen = SimFlood + SimFade; phRem = retEnd - e; }
        else { phLen = SimRest; phRem = SimRest - (e - retEnd); }
        values["/match/time"] = matchT;
        values["/phase/remaining"] = Mathf.Max(0f, phRem);
        values["/phase/length"] = phLen;
        if (e < 0f || e >= retEnd) { stage = AmplifyShow.Live; gain = 0.35f; }
        else if (e < SimIntro) { stage = AmplifyShow.BreakIn; gain = Mathf.Lerp(0.35f, 0.6f, e / SimIntro); }
        else if (e < SimIntro + SimChallenge) { stage = AmplifyShow.Challenge; gain = Mathf.Lerp(0.6f, 1f, Mathf.Clamp01((e - SimIntro) / 15f)); }
        else if (e < dur - SimCountdown) { stage = AmplifyShow.Ambient; gain = 0.5f; unify = 0.35f; }
        else if (e < dur) { stage = AmplifyShow.Countdown; gain = Mathf.Lerp(0.6f, 1f, (e - (dur - SimCountdown)) / SimCountdown); }
        else
        {
            stage = AmplifyShow.Return;
            float r = e - dur;
            if (r < SimFlood) { flood = Mathf.Clamp01(r / 0.4f); gain = 1f; unify = 1f; }
            else { float k = Mathf.SmoothStep(0f, 1f, (r - SimFlood) / SimFade); flood = 1f - k; gain = Mathf.Lerp(1f, 0.35f, k); unify = 1f - k; }
        }
        if (stage >= AmplifyShow.BreakIn && stage <= AmplifyShow.Countdown) remaining = dur - e;

        // stage edges: reset scores at commercial-in, lock the winner at commercial-out
        if (stage != simLastStage)
        {
            if (stage == AmplifyShow.BreakIn) { for (int i = 0; i < 4; i++) simScore[i] = 0f; simWinner = -1; }
            if (stage == AmplifyShow.Return)
            {
                simWinner = 0;
                for (int i = 1; i < 4; i++) if (simScore[i] > simScore[simWinner]) simWinner = i;
                simPeak = 1f;
            }
            if (stage == AmplifyShow.Challenge) simPeak = 1f;
            simLastStage = stage;
        }

        float raw = Mathf.Clamp01(0.30f + 0.20f * Mathf.Sin(t * 0.7f) + 0.35f * Mathf.PerlinNoise(t * 1.3f, 0.3f));
        values["/crowd/level"] = raw * gain;
        values["/crowd/low"] = Mathf.PerlinNoise(t * 0.9f, 10f);
        values["/crowd/mid"] = Mathf.PerlinNoise(t * 1.7f, 20f);
        values["/crowd/high"] = Mathf.PerlinNoise(t * 2.3f, 30f);
        float moodTarget = stage == AmplifyShow.Challenge && e < SimIntro + SimChallenge * 0.45f ? 0f
                         : stage >= AmplifyShow.Challenge ? 1f : Mathf.Clamp01(0.5f + 0.5f * Mathf.Sin(t * 0.15f));
        values["/crowd/mood"] = Mathf.MoveTowards(Get("/crowd/mood", 0.5f), moodTarget, dt * 1.2f);

        // peaks: random crowd pops, regular waves late in the challenge, 3-2-1 in the countdown
        simPeak = Mathf.Max(0f, simPeak - dt / 1.2f);
        if (t >= nextSimPeak) { simPeak = 1f; nextSimPeak = t + (stage == AmplifyShow.Live ? 9f : 6f); }
        int count = Mathf.CeilToInt(remaining);
        if (stage == AmplifyShow.Countdown && count <= 3 && count < simLastCount) simPeak = 1f;
        simLastCount = stage == AmplifyShow.Countdown ? count : 99;
        values["/crowd/peak"] = simPeak;

        float mean = 0f;
        float[] lv = simLv;
        for (int i = 0; i < 4; i++)
        {
            lv[i] = Mathf.Clamp01(0.15f + 0.65f * Mathf.PerlinNoise(t * 0.6f + i * 17f, i * 3.1f));
            mean += lv[i] * 0.25f;
        }
        float kl = Mathf.Exp(-dt / 8f), tot = 0f, totLive = 0f;
        bool scoring = stage == AmplifyShow.Challenge || stage == AmplifyShow.Ambient || stage == AmplifyShow.Countdown;
        for (int i = 0; i < 4; i++)
        {
            simLive[i] = simLive[i] * kl + lv[i] * dt;
            if (scoring) simScore[i] += lv[i] * dt;
            tot += simScore[i]; totLive += simLive[i];
        }
        bool useBreak = (scoring || stage == AmplifyShow.Return) && tot > 1e-5f;
        for (int i = 0; i < 4; i++)
        {
            values[AmplifyShow.LevelAddr[i]] = Mathf.Clamp01(Mathf.Lerp(lv[i], mean, unify) * gain);
            values[AmplifyShow.ScoreAddr[i]] = useBreak ? simScore[i] / tot : (totLive > 1e-5f ? simLive[i] / totLive : 0.25f);
        }

        values["/crowd/stage"] = stage;
        values["/crowd/arc"] = gain;
        values["/crowd/energy"] = Mathf.Clamp01(simPeak * 0.8f + (stage == AmplifyShow.Countdown ? 0.3f : 0f));
        values["/crowd/finale"] = 0f;
        values["/break/remaining"] = remaining;
        values["/break/winner"] = simWinner;
        values["/break/flood"] = flood;
    }
}
