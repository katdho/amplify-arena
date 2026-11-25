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
            thread = new Thread(ListenLoop) { IsBackground = true, Name = "EchoChamber OSC" };
            thread.Start();
            Debug.Log("[EchoChamber] Listening for OSC on UDP port " + port);
        }
        catch (Exception e)
        {
            running = false;
            Debug.LogWarning("[EchoChamber] Could not open UDP port " + port + ": " + e.Message);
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
                Debug.LogWarning("[EchoChamber] OSC parse error: " + e.Message);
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

    void Simulate()
    {
        float t = Time.time;
        float dt = Time.deltaTime;

        float lvl = Mathf.Clamp01(0.30f + 0.20f * Mathf.Sin(t * 0.7f) + 0.35f * Mathf.PerlinNoise(t * 1.3f, 0.3f));
        values["/crowd/level"] = lvl;
        values["/crowd/low"] = Mathf.PerlinNoise(t * 0.9f, 10f);
        values["/crowd/mid"] = Mathf.PerlinNoise(t * 1.7f, 20f);
        values["/crowd/high"] = Mathf.PerlinNoise(t * 2.3f, 30f);
        values["/crowd/mood"] = Mathf.Clamp01(0.5f + 0.5f * Mathf.Sin(t * 0.15f));

        simPeak = Mathf.Max(0f, simPeak - dt / 1.5f);
        if (t >= nextSimPeak) { simPeak = 1f; nextSimPeak = t + 6f; }
        values["/crowd/peak"] = simPeak;

        string[] names = { "A", "B", "C", "D" };
        for (int i = 0; i < names.Length; i++)
            values["/section" + names[i] + "/level"] =
                Mathf.Clamp01(0.15f + 0.65f * Mathf.PerlinNoise(t * 0.6f + i * 17f, i * 3.1f));
    }
}