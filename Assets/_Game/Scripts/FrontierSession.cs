using System;
using FantasyRTS.Simulation;
using FishNet.Broadcast;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Managing.Object;
using FishNet.Managing.Transporting;
using FishNet.Transporting;
using FishNet.Transporting.Tugboat;
using UnityEngine;

public struct FrontierInput : IBroadcast { public string json; }
public struct FrontierFrame : IBroadcast { public string json; public string notice; }

public sealed class FrontierSession : IDisposable
{
    NetworkManager network;
    NetworkConnection peer;
    SinglePrefabObjects prefabs;
    public Action Connected;
    public Action<BattleState,string> Received;
    public Func<BattleOrder,string> Command;
    public string status;
    public bool failed;
    string notice;
    bool closed;

    public void Open(bool host,bool steam,string address,uint appId)
    {
        if (steam && !Steamworks.SteamClient.IsValid) Steamworks.SteamClient.Init(appId,true);
        var root = new GameObject("Frontier FishNet");
        root.SetActive(false);
        var transport = root.AddComponent<TransportManager>();
        if (steam) transport.Transport = root.AddComponent<FishyFacepunch.FishyFacepunch>();
        else transport.Transport = root.AddComponent<Tugboat>();
        network = root.AddComponent<NetworkManager>();
        prefabs = ScriptableObject.CreateInstance<SinglePrefabObjects>();
        network.SpawnablePrefabs = prefabs;
        root.SetActive(true);
        transport.Transport.SetMaximumClients(1);
        if (host)
        {
            status = steam ? "Steam ID  "+Steamworks.SteamClient.SteamId : "Waiting on LAN port "+transport.Transport.GetPort();
            network.ServerManager.RegisterBroadcast<FrontierInput>(OnInput);
            network.ServerManager.OnAuthenticationResult += (connection,ok) =>
            {
                if (!ok || peer != null || closed) return;
                peer = connection;
                Connected?.Invoke();
            };
            network.ServerManager.OnRemoteConnectionState += (connection,args) =>
            {
                if (connection==peer && args.ConnectionState==RemoteConnectionState.Stopped) Fail();
            };
            network.ServerManager.OnServerConnectionState += args =>
            {
                if (args.ConnectionState==LocalConnectionState.Stopped) Fail();
            };
            if (!network.ServerManager.StartConnection()) Fail();
        }
        else
        {
            status = "Connecting...";
            network.ClientManager.RegisterBroadcast<FrontierFrame>((frame,channel) =>
            {
                if (!closed) Received?.Invoke(JsonUtility.FromJson<BattleState>(frame.json),frame.notice);
            });
            network.ClientManager.OnClientConnectionState += args =>
            {
                if (args.ConnectionState==LocalConnectionState.Stopped) Fail();
            };
            if (!network.ClientManager.StartConnection(address)) Fail();
        }
    }

    void Fail()
    {
        if (closed) return;
        failed = true;
        status = "Disconnected or connection failed";
    }

    void OnInput(NetworkConnection from, FrontierInput input, Channel channel)
    {
        if (closed || from!=peer || string.IsNullOrEmpty(input.json) || input.json.Length>4096) return;
        try { notice = Command(JsonUtility.FromJson<BattleOrder>(input.json)); }
        catch (ArgumentException) { notice = "Invalid order"; }
    }

    public void Send(BattleOrder order) =>
        network.ClientManager.Broadcast(new FrontierInput {json=JsonUtility.ToJson(order)});

    public void Publish(BattleState state)
    {
        if (peer!=null && !failed)
            network.ServerManager.Broadcast(peer,new FrontierFrame {json=JsonUtility.ToJson(state),notice=notice});
    }

    public void Dispose()
    {
        closed = true;
        if (!network) return;
        if (network.IsClientStarted) network.ClientManager.StopConnection();
        if (network.IsServerStarted) network.ServerManager.StopConnection(true);
        UnityEngine.Object.Destroy(network.gameObject);
        UnityEngine.Object.Destroy(prefabs);
    }
}
