using Blasphemous.Multiplayer.Common;
using Blasphemous.Multiplayer.Common.Enums;
using Blasphemous.Multiplayer.Server.Models;
using SimpleTCP;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Blasphemous.Multiplayer.Server;

public class Server
{
    private readonly int _maxPlayers;
    private readonly string _password;

    private SimpleTcpServer server;
    private Dictionary<string, PlayerInfo> connectedPlayers;
    private readonly List<string> _connectionOrder = new List<string>();
    // How often each enemy has died since the first player joined, by scene and enemy.
    private readonly Dictionary<(string scene, string enemy), int> _enemyDeaths = new Dictionary<(string scene, string enemy), int>();
    // SimpleTCP listens on every local address with a thread of its own, so a player on localhost and one on the
    // LAN arrive on different threads. Everything they bring in is handled one at a time.
    private readonly object _receiveLock = new object();
    // Per client: the start of a message whose rest has not arrived yet.
    private readonly Dictionary<string, List<byte>> _receiveBuffers = new Dictionary<string, List<byte>>();
    // Debug enemy IDs are assigned here so every client in a room uses the same one; never reused in a session.
    private long _debugSpawnSequence;
    private SceneAuthorityManager _sceneAuthority = new SceneAuthorityManager();
    private readonly object _diagnosticLock = new object();
    private string _diagnosticSessionId;
    private string _diagnosticCollectorIp;
    private Stopwatch _diagnosticSessionClock;
    private long _diagnosticRelaySequence;
    private readonly Queue<byte[]> _diagnosticHistory = new Queue<byte[]>();
    private const int DiagnosticHistoryLimit = 256;

    public Server(int maxPlayers, string password)
    {
        // Change how this works later
        _maxPlayers = maxPlayers;
        _password = password;
    }

    public Dictionary<string, PlayerInfo> getPlayers()
    {
        return connectedPlayers;
    }

    public bool DelayDisabled
    {
        get => server != null && server.DelayDisabled;
        set
        {
            if (server != null)
                server.DelayDisabled = value;
        }
    }

    public bool Start(int port)
    {
        connectedPlayers = new Dictionary<string, PlayerInfo>();
        _connectionOrder.Clear();
        _enemyDeaths.Clear();
        _receiveBuffers.Clear();
        _bossScene = null;
        _bossEntry = null;
        _sceneAuthority = new SceneAuthorityManager();
        _diagnosticSessionId = Guid.NewGuid().ToString("N");
        _diagnosticCollectorIp = null;
        _diagnosticRelaySequence = 0;
        _diagnosticHistory.Clear();
        _diagnosticSessionClock = Stopwatch.StartNew();

        try
        {
            server = new SimpleTcpServer();
            server.ClientConnected += clientConnected;
            server.ClientDisconnected += clientDisconnected;
            server.DataReceived += Receive;
            server.Start(port);
            server.DelayDisabled = true;
        }
        catch (System.Net.Sockets.SocketException)
        {
            return false;
        }

        return true;
    }

    private void Send(string ip, byte[] data, NetworkType dataType)
    {
        if (data != null && data.Length > 0)
        {
            List<byte> list = new List<byte>(BitConverter.GetBytes((ushort)data.Length));
            list.Add((byte)dataType);
            list.AddRange(data);

            try
            {
                server.Send(ip, list.ToArray());
            }
            catch (Exception)
            {
                Logger.Error("Couldn't send data to " + ip + "!");
            }
        }
    }

    // Data should be formatted as length length type data
    private void Receive(object sender, SimpleTCP.DataReceivedEventArgs e)
    {
        lock (_receiveLock)
        {
            // TCP is a stream: a message can arrive in pieces. An incomplete one waits for the rest.
            if (!_receiveBuffers.TryGetValue(e.ip, out List<byte> buffer))
                _receiveBuffers[e.ip] = buffer = new List<byte>();
            buffer.AddRange(e.data);

            int startIdx = 0;
            while (buffer.Count - startIdx >= 3)
            {
                int length = buffer[startIdx] | (buffer[startIdx + 1] << 8);
                if (buffer.Count - startIdx < 3 + length)
                    break;

                NetworkType type = (NetworkType)buffer[startIdx + 2];
                byte[] messageData = buffer.GetRange(startIdx + 3, length).ToArray();
                startIdx += 3 + length;

                //Logger.Info($"Received {type} packet: {length} bytes");
                try
                {
                    processDataReceived(type, messageData);
                }
                catch (Exception ex)
                {
                    Logger.Error($"Failed to process a {type} message from {e.ip}: {ex}");
                }
            }
            buffer.RemoveRange(0, startIdx);
        }

        // Determines which received function to call based on the type
        void processDataReceived(NetworkType type, byte[] data)
        {
            switch (type)
            {
                case NetworkType.Position:      ReceivePosition(e.ip, data); break;
                case NetworkType.Animation:     ReceiveAnimation(e.ip, data); break;
                case NetworkType.Direction:     ReceiveDirection(e.ip, data); break;
                case NetworkType.EnterScene:    receivePlayerEnterScene(e.ip, data); break;
                case NetworkType.LeaveScene:    receivePlayerLeaveScene(e.ip, data); break;
                case NetworkType.Skin:          receivePlayerSkin(e.ip, data); break;
                case NetworkType.Team:          receivePlayerTeam(e.ip, data); break;
                case NetworkType.Intro:         receivePlayerIntro(e.ip, data); break;
                case NetworkType.Progress:      receivePlayerProgress(e.ip, data); break;
                case NetworkType.Attack:        receivePlayerAttack(e.ip, data); break;
                case NetworkType.Effect:        receivePlayerEffect(e.ip, data); break;
                case NetworkType.Ping:          ReceivePing(e.ip, data); break;
                case NetworkType.WorldReset:   receivePlayerWorldReset(e.ip, data); break;
                case NetworkType.EnemyDeath:   receivePlayerEnemyDeath(e.ip, data); break;
                case NetworkType.EnemyRoster:  receivePlayerEnemyRoster(e.ip, data); break;
                case NetworkType.EnemyHealth:  Logger.Warn("Ignored legacy non-authoritative enemy health packet"); break;
                case NetworkType.EnemyHit:     receivePlayerEnemyHit(e.ip, data); break;
                case NetworkType.EnemyDamageReport: receivePlayerEnemyDamageReport(e.ip, data); break;
                case NetworkType.EnemyStateReport: receivePlayerEnemyStateReport(e.ip, data); break;
                case NetworkType.EnemyExecutionStarted: receivePlayerEnemyExecutionStarted(e.ip, data); break;
                case NetworkType.EnemyDebugSpawn: receivePlayerEnemyDebugSpawn(e.ip, data); break;
                case NetworkType.BreakableBroken: receivePlayerBreakableBroken(e.ip, data); break;
                case NetworkType.EnemyHeadSpawn: receivePlayerEnemyHeadSpawn(e.ip, data); break;
                case NetworkType.EnemyPropEvent: receivePlayerEnemyPropEvent(e.ip, data); break;
                case NetworkType.EnemyPosition: receivePlayerEnemyPosition(e.ip, data); break;
                case NetworkType.PlayerImpact: receivePlayerImpact(e.ip, data); break;
                case NetworkType.EnemyAttack: receivePlayerEnemyAttack(e.ip, data); break;
                case NetworkType.DiagnosticBatch: receiveDiagnosticBatch(e.ip, data); break;
                case NetworkType.PlayerLife: receivePlayerLife(e.ip, data); break;
                default:
                    Logger.Error($"Data type '{type}' is not valid"); break;
            }
        }
    }

    private void clientConnected(object sender, ClientConnectionEventArgs e)
    {
        Logger.Info("Client connected at " + e.ip);
        lock (_receiveLock)
            _receiveBuffers.Remove(e.ip);
    }

    private void clientDisconnected(object sender, ClientConnectionEventArgs e)
    {
        lock (_receiveLock)
            RemoveClient(e);
    }

    private void RemoveClient(ClientConnectionEventArgs e)
    {
        Logger.Info("Client disconnected at " + e.ip);
        _receiveBuffers.Remove(e.ip);

        // Make sure this client was actually connected, not just rejected from server
        if (!connectedPlayers.ContainsKey(e.ip))
            return;

        // Send that this player has disconnected & remove them.
        sendPlayerConnection(e.ip, false);
        bool collectorDisconnected;
        lock (_diagnosticLock)
            collectorDisconnected = _diagnosticCollectorIp == e.ip;

        List<SceneAuthorityManager.Update> sceneUpdates = _sceneAuthority.Leave(e.ip);
        connectedPlayers.Remove(e.ip);
        _connectionOrder.Remove(e.ip);
        // Everyone who joins from here on starts at zero together.
        if (connectedPlayers.Count == 0)
            _enemyDeaths.Clear();
        ApplySceneAuthorityUpdates(sceneUpdates);
        // The last living player may have just left.
        CheckGameOver();
        BroadcastHost();

        if (collectorDisconnected)
            AssignDiagnosticCollector();

        Core.removeUnusedGameData(connectedPlayers);
    }

    private PlayerInfo getCurrentPlayer(string ip)
    {
        if (connectedPlayers.ContainsKey(ip))
            return connectedPlayers[ip];

        Logger.Warn("Data for " + ip + " has not been created yet!");
        return new PlayerInfo(string.Empty, 1);
    }

    private List<byte> addPlayerNameToData(string name)
    {
        byte[] nameBytes = Encoding.UTF8.GetBytes(name);

        List<byte> data = new List<byte>();
        data.Add((byte)nameBytes.Length);
        data.AddRange(nameBytes);
        return data;
    }

    // Position

    private void SendPosition(string playerIp)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        foreach (string ip in connectedPlayers.Keys)
        {
            if (playerIp != ip && current.isInSameScene(connectedPlayers[ip]))
            {
                // Send this player's updated position
                Send(ip, GetPositionPacket(current), NetworkType.Position);
            }
        }
    }

    private void ReceivePosition(string playerIp, byte[] data)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        current.xPos = BitConverter.ToSingle(data, 0);
        current.yPos = BitConverter.ToSingle(data, 4);

        SendPosition(playerIp);
    }

    private byte[] GetPositionPacket(PlayerInfo player)
    {
        List<byte> bytes = addPlayerNameToData(player.name);
        bytes.AddRange(BitConverter.GetBytes(player.xPos));
        bytes.AddRange(BitConverter.GetBytes(player.yPos));
        return bytes.ToArray();
    }

    // Animation

    private void SendAnimation(string playerIp)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        foreach (string ip in connectedPlayers.Keys)
        {
            if (playerIp != ip && current.isInSameScene(connectedPlayers[ip]))
            {
                // Send this player's updated animation
                Send(ip, GetAnimationPacket(current), NetworkType.Animation);
            }
        }
    }

    private void ReceiveAnimation(string playerIp, byte[] data)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        current.animation = data[0];

        SendAnimation(playerIp);
    }

    private byte[] GetAnimationPacket(PlayerInfo player)
    {
        List<byte> bytes = addPlayerNameToData(player.name);
        bytes.Add(player.animation);
        return bytes.ToArray();
    }

    // Direction

    private void SendDirection(string playerIp)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        foreach (string ip in connectedPlayers.Keys)
        {
            if (playerIp != ip && current.isInSameScene(connectedPlayers[ip]))
            {
                // Send this player's updated direction
                Send(ip, GetDirectionPacket(current), NetworkType.Direction);
            }
        }
    }

    private void ReceiveDirection(string playerIp, byte[] data)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        current.facingDirection = BitConverter.ToBoolean(data);

        SendDirection(playerIp);
    }

    private byte[] GetDirectionPacket(PlayerInfo player)
    {
        List<byte> bytes = addPlayerNameToData(player.name);
        bytes.AddRange(BitConverter.GetBytes(player.facingDirection));
        return bytes.ToArray();
    }

    // Enter scene

    private void sendPlayerEnterScene(string playerIp) // Optimize these send functions to combine them together
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        foreach (string ip in connectedPlayers.Keys)
        {
            if (playerIp != ip)
            {
                // Send that this player has entered a new scene
                Send(ip, getScenePacket(current), NetworkType.EnterScene);

                if (current.isInSameScene(connectedPlayers[ip]))
                {
                    // If in same scene, also send position data to each one
                    Send(ip, GetPositionPacket(current), NetworkType.Position);
                    Send(ip, GetAnimationPacket(current), NetworkType.Animation);
                    Send(ip, GetDirectionPacket(current), NetworkType.Direction);

                    Send(playerIp, GetPositionPacket(connectedPlayers[ip]), NetworkType.Position);
                    Send(playerIp, GetAnimationPacket(connectedPlayers[ip]), NetworkType.Animation);
                    Send(playerIp, GetDirectionPacket(connectedPlayers[ip]), NetworkType.Direction);
                }
            }
        }
    }

    private void receivePlayerEnterScene(string playerIp, byte[] data)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        string nextScene = Encoding.UTF8.GetString(data);

        // Treat EnterScene as a move if a previous LeaveScene was missed.
        // This keeps the player roster and scene-host membership from diverging.
        if (!string.IsNullOrEmpty(current.sceneName) &&
            !string.Equals(current.sceneName, nextScene, StringComparison.Ordinal))
        {
            sendPlayerLeaveScene(playerIp);
            current.sceneName = string.Empty;
        }

        current.sceneName = nextScene;
        current.enteringBossRoom = false;
        sendPlayerEnterScene(playerIp);
        ApplySceneAuthorityUpdates(_sceneAuthority.Enter(playerIp, current.name, current.sceneName));
    }

    private byte[] getScenePacket(PlayerInfo player)
    {
        List<byte> bytes = addPlayerNameToData(player.name);
        bytes.AddRange(Encoding.UTF8.GetBytes(player.sceneName));
        return bytes.ToArray();
    }

    // Leave scene

    private void sendPlayerLeaveScene(string playerIp)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        current.xPos = 0;
        current.yPos = 0;
        current.animation = 0;
        current.facingDirection = false;

        foreach (string ip in connectedPlayers.Keys)
        {
            if (playerIp != ip)
            {
                // Send that this player has left their old scene
                Send(ip, Encoding.UTF8.GetBytes(current.name), NetworkType.LeaveScene);
            }
        }
    }

    private void receivePlayerLeaveScene(string playerIp, byte[] data)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);

        sendPlayerLeaveScene(playerIp);
        List<SceneAuthorityManager.Update> sceneUpdates = _sceneAuthority.Leave(playerIp);
        current.sceneName = "";
        ApplySceneAuthorityUpdates(sceneUpdates);
    }


    // Server-assigned scene authority

    private void SendSceneAuthoritySnapshots(string playerIp)
    {
        foreach (SceneAuthorityManager.Update snapshot in _sceneAuthority.GetSnapshots())
            SendSceneAuthority(playerIp, snapshot);
    }

    private void ApplySceneAuthorityUpdates(List<SceneAuthorityManager.Update> updates)
    {
        if (updates == null)
            return;

        foreach (SceneAuthorityManager.Update update in updates)
        {
            foreach (string recipientIp in update.Recipients)
            {
                if (connectedPlayers.ContainsKey(recipientIp))
                    SendSceneAuthority(recipientIp, update);
            }

            Logger.Info($"Scene authority changed: scene={update.SceneName}, host={(string.IsNullOrEmpty(update.HostName) ? "<none>" : update.HostName)}, epoch={update.Epoch}");
        }
    }

    private void SendSceneAuthority(string playerIp, SceneAuthorityManager.Update update)
    {
        using (MemoryStream stream = new MemoryStream())
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
        {
            writer.Write(update.SceneName);
            writer.Write(update.HostName);
            writer.Write(update.Epoch);
            Send(playerIp, stream.ToArray(), NetworkType.SceneAuthority);
        }
    }

    // Skin

    private void sendPlayerSkin(string playerIp)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        foreach (string ip in connectedPlayers.Keys)
        {
            if (playerIp != ip)
            {
                // Send this player's updated skin
                Send(ip, getSkinPacket(current), NetworkType.Skin);
            }
        }
    }

    private void receivePlayerSkin(string playerIp, byte[] data)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        current.skin = data;

        sendPlayerSkin(playerIp);
    }

    private byte[] getSkinPacket(PlayerInfo player)
    {
        List<byte> bytes = addPlayerNameToData(player.name);
        bytes.AddRange(player.skin);
        return bytes.ToArray();
    }

    // Team

    private void sendPlayerTeam(string playerIp)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        foreach (string ip in connectedPlayers.Keys)
        {
            if (playerIp != ip)
            {
                Send(ip, getTeamPacket(current), NetworkType.Team);
            }
        }

        // Send all of the server data to this player for them to merge
        Logger.Info("Sending all server data to " + playerIp);
        for (byte i = 0; i < TeamInfo.NUMBER_OF_PROGRESS_TYPES; i++)
        {
            Dictionary<string, byte> progressSet = Core.getTeamData(current.team).GetTeamProgressSet(i);
            foreach (string id in progressSet.Keys)
            {
                byte value = progressSet[id];
                if (i == 6 && id == "FLASK")
                {
                    Logger.Info("Send all server flask: " + value);
                    value -= Core.getTeamData(current.team).GetTeamProgressValue(6, "FLASKHEALTH");
                    Logger.Info("Send all send flask: " + value);
                }
                Send(playerIp, getProgressPacket("*", i, value, id), NetworkType.Progress);
            }
        }
    }

    private void receivePlayerTeam(string playerIp, byte[] data)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        current.team = data[0];

        sendPlayerTeam(playerIp);
        Core.removeUnusedGameData(connectedPlayers);
    }

    private byte[] getTeamPacket(PlayerInfo player)
    {
        List<byte> bytes = addPlayerNameToData(player.name);
        bytes.Add(player.team);
        return bytes.ToArray();
    }

    // Connection

    private void sendPlayerConnection(string playerIp, bool connected)
    {
        // Send message to all other connected ips
        PlayerInfo current = getCurrentPlayer(playerIp);
        foreach (string ip in connectedPlayers.Keys)
        {
            if (playerIp != ip)
            {
                Send(ip, getConnectionPacket(current, connected), NetworkType.Connection);
            }
        }
    }

    private byte[] getConnectionPacket(PlayerInfo player, bool connected)
    {
        List<byte> bytes = addPlayerNameToData(player.name);
        bytes.AddRange(BitConverter.GetBytes(connected));
        return bytes.ToArray();
    }

    // Intro

    private void sendPlayerIntro(string playerIp, RefusalType response)
    {
        Send(playerIp, getIntroPacket((byte)response), NetworkType.Intro);

        // Only send rest of data if successful connection
        if (response > 0)
            return;

        PlayerInfo current = getCurrentPlayer(playerIp);
        foreach (string ip in connectedPlayers.Keys)
        {
            if (playerIp != ip)
            {
                // Send all other connected players and their important data
                Send(playerIp, getConnectionPacket(connectedPlayers[ip], true), NetworkType.Connection);
                Send(playerIp, getSkinPacket(connectedPlayers[ip]), NetworkType.Skin);
                Send(playerIp, getTeamPacket(connectedPlayers[ip]), NetworkType.Team);
                Send(playerIp, getLifeStatePacket(connectedPlayers[ip]), NetworkType.PlayerLife);
                if (connectedPlayers[ip].sceneName != "")
                {
                    Send(playerIp, getScenePacket(connectedPlayers[ip]), NetworkType.EnterScene);
                    if (current.isInSameScene(connectedPlayers[ip]))
                    {
                        Send(playerIp, GetPositionPacket(connectedPlayers[ip]), NetworkType.Position);
                        Send(playerIp, GetAnimationPacket(connectedPlayers[ip]), NetworkType.Animation);
                        Send(playerIp, GetDirectionPacket(connectedPlayers[ip]), NetworkType.Direction);
                    }
                }
            }
        }

        SendSceneAuthoritySnapshots(playerIp);
    }

    private void receivePlayerIntro(string playerIp, byte[] data)
    {
        int idx = 0;

        // Ensure the server doesn't have max number of players
        if (connectedPlayers.Count >= _maxPlayers)
        {
            Logger.Warn("Player connection rejected: Player limit reached");
            sendPlayerIntro(playerIp, RefusalType.PlayerLimit);
            return;
        }

        // Ensure there are no duplicate ips
        if (connectedPlayers.ContainsKey(playerIp))
        {
            Logger.Warn("Player connection rejected: Duplicate ip address");
            sendPlayerIntro(playerIp, RefusalType.DuplicateIp);
            return;
        }

        byte protocol = data[idx++];

        // Ensure the protocol version matches
        if (protocol != Protocol.VERSION)
        {
            Logger.Warn("Player connection rejected: Protocol version doesn't match");
            sendPlayerIntro(playerIp, RefusalType.Protocol);
            return;
        }

        byte roomLength = data[idx];
        string room = Encoding.UTF8.GetString(data, idx + 1, roomLength);
        idx += roomLength + 1;

        byte nameLength = data[idx];
        string name = Encoding.UTF8.GetString(data, idx + 1, nameLength);
        idx += nameLength + 1;

        // Ensure there are no duplicate names
        foreach (PlayerInfo player in connectedPlayers.Values)
        {
            if (player.name == name)
            {
                Logger.Warn("Player connection rejected: Duplicate name");
                sendPlayerIntro(playerIp, RefusalType.DuplicateName);
                return;
            }
        }

        byte passwordLength = data[idx];
        string password = passwordLength == 0 ? null : Encoding.UTF8.GetString(data, idx + 1, passwordLength);
        idx += passwordLength + 1;

        // Ensure the password is correct
        if (!string.IsNullOrEmpty(_password) && (password == null || password != _password))
        {
            Logger.Warn("Player connection rejected: Incorrect password");
            sendPlayerIntro(playerIp, RefusalType.Password);
            return;
        }

        byte team = data[idx];

        // Add new connected player
        Logger.Info("Player connection accepted");
        PlayerInfo newPlayer = new PlayerInfo(name, team);
        connectedPlayers.Add(playerIp, newPlayer);
        _connectionOrder.Add(playerIp);
        bool collectorAssigned = false;
        lock (_diagnosticLock)
        {
            if (string.IsNullOrEmpty(_diagnosticCollectorIp))
            {
                _diagnosticCollectorIp = playerIp;
                collectorAssigned = true;
            }
        }

        sendPlayerConnection(playerIp, true);
        sendPlayerIntro(playerIp, RefusalType.Accepted);
        SendEnemyDeathCounts(playerIp);
        BroadcastHost();
        BroadcastDiagnosticCollectorAssignment();
        if (collectorAssigned)
            ReplayDiagnosticHistory();
    }

    private byte[] getIntroPacket(byte response)
    {
        return new byte[] { response };
    }

    // Progress

    private void sendPlayerProgress(string playerIp, byte type, byte value, string id)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        foreach (string ip in connectedPlayers.Keys)
        {
            if (playerIp != ip && current.team == getCurrentPlayer(ip).team)
            {
                Send(ip, getProgressPacket(current.name, type, value, id), NetworkType.Progress);
            }
        }
    }

    private void receivePlayerProgress(string playerIp, byte[] data)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        byte progressType = data[0];
        byte progressValue = data[1];
        string progressId = Encoding.UTF8.GetString(data, 2, data.Length - 2);

        // Add the progress to the server data, and if it's new send it to the rest of the players
        if (!Core.getTeamData(current.team).AddTeamProgress(progressId, progressType, progressValue))
        {
            Logger.ProgressBad($"Received duplicated or inferior progress from {current.name}: {progressId}, Type {progressType}, Value {progressValue}");
            return;
        }

        if (progressType >= 0 && progressType <= 5)
        {
            // Item
            Logger.ProgressGood($"{(progressValue == 0 ? "Received new" : "Lost an")} item from {current.name}: {progressId}");
        }
        else if (progressType == 6)
        {
            // Stat
            Logger.ProgressGood($"Received new stat upgrade from {current.name}: {progressId} level {progressValue + 1}");
        }
        else if (progressType == 7)
        {
            // Skill
            Logger.ProgressGood($"Received new skill from {current.name}: {progressId}");
        }
        else if (progressType == 8)
        {
            // Map cell
            Logger.ProgressGood($"Received new map cell from {current.name}: {progressId}");
        }
        else if (progressType == 9)
        {
            // Flag
            Logger.ProgressGood($"Received new flag from {current.name}: {progressId}");
        }
        else if (progressType == 10)
        {
            // Pers. object
            Logger.ProgressGood($"Received new pers. object from {current.name}: {progressId}");
        }
        else if (progressType == 11)
        {
            // Teleport
            Logger.ProgressGood($"Received new teleport location from {current.name}: {progressId}");
        }
        else if (progressType == 12)
        {
            // Church donation
            Logger.ProgressGood($"Received new tear donation from {current.name}: {progressValue}");
        }
        else if (progressType == 13)
        {
            // Miriam status
            Logger.ProgressGood($"Received new miriam status from {current.name}: {progressId}");
        }

        // If this is a stat upgrade, might have to do something extra with flask/flaskhealth
        if (progressType == 6)
        {
            if (progressId == "FLASK")
            {
                Logger.Info("Received flask level: " + progressValue);
                byte flaskHealthUpgrades = Core.getTeamData(current.team).GetTeamProgressValue(6, "FLASKHEALTH");
                progressValue -= flaskHealthUpgrades;
                Logger.Info("Flask level sent out: " + progressValue);
            }
            else if (progressId == "FLASKHEALTH")
            {
                byte flaskUpgrades = Core.getTeamData(current.team).GetTeamProgressValue(6, "FLASK");
                Logger.Info("Flask level stored: " + flaskUpgrades);
                Logger.Info("Flask level sent: " + (byte)(flaskUpgrades - progressValue));
                sendPlayerProgress(playerIp, 6, (byte)(flaskUpgrades - progressValue), "FLASK");
            }
        }

        sendPlayerProgress(playerIp, progressType, progressValue, progressId);
    }

    private byte[] getProgressPacket(string nameOrStar, byte type, byte value, string id)
    {
        List<byte> bytes = addPlayerNameToData(nameOrStar);
        bytes.Add(type);
        bytes.Add(value);
        bytes.AddRange(Encoding.UTF8.GetBytes(id));
        return bytes.ToArray();
    }

    // Attack

    private void sendPlayerAttack(string playerIp, byte[] attackData)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        foreach (string ip in connectedPlayers.Keys)
        {
            if (playerIp != ip && current.isInSameScene(connectedPlayers[ip]))
            {
                // Send this player's attack
                Send(ip, getAttackPacket(current, attackData), NetworkType.Attack);
            }
        }
    }

    private void receivePlayerAttack(string playerIp, byte[] data)
    {
        sendPlayerAttack(playerIp, data);
    }

    private byte[] getAttackPacket(PlayerInfo player, byte[] attackData)
    {
        List<byte> bytes = addPlayerNameToData(player.name);
        bytes.AddRange(attackData);
        return bytes.ToArray();
    }

    // Shared decor breakables

    private void receivePlayerBreakableBroken(string playerIp, byte[] data)
    {
        try
        {
            string sceneName;
            using (MemoryStream stream = new MemoryStream(data))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                sceneName = reader.ReadString(); string objectName = reader.ReadString();
                float x = reader.ReadSingle(); float y = reader.ReadSingle(); bool flipX = reader.ReadBoolean();
                if (stream.Position != stream.Length || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(objectName)) return;
            }
            PlayerInfo sender = getCurrentPlayer(playerIp);
            if (sender == null || sender.sceneName != sceneName)
            {
                Logger.Warn($"Rejected breakable from another scene: player={sender?.name}, scene={sceneName}");
                return;
            }
            List<byte> routed = addPlayerNameToData(sender.name);
            routed.AddRange(data);
            // Every other player: those in the scene replay it, the others remember it for when they enter.
            foreach (string ip in connectedPlayers.Keys)
                if (playerIp != ip && connectedPlayers[ip] != null)
                    Send(ip, routed.ToArray(), NetworkType.BreakableBroken);
        }
        catch (Exception ex) { Logger.Warn($"Ignored malformed breakable packet: {ex.GetType().Name}: {ex.Message}"); }
    }

    // Shared Prie Dieu enemy respawn

    private void receivePlayerWorldReset(string playerIp, byte[] data)
    {
        if (data == null || data.Length == 0)
        {
            Logger.Warn("Received invalid world reset packet");
            return;
        }

        PlayerInfo current = getCurrentPlayer(playerIp);
        string sceneName = Encoding.UTF8.GetString(data);

        // Only accept a reset for the sender's current scene.
        if (current == null || string.IsNullOrEmpty(sceneName) || current.sceneName != sceneName)
        {
            Logger.Warn("Rejected world reset from invalid scene");
            return;
        }

        foreach (string ip in connectedPlayers.Keys)
        {
            if (playerIp != ip && current.isInSameScene(connectedPlayers[ip]) && connectedPlayers[ip].sceneName == sceneName)
                Send(ip, data, NetworkType.WorldReset);
        }
    }

    // Effect

    private void sendPlayerEffect(string playerIp, byte effect)
    {
        PlayerInfo current = getCurrentPlayer(playerIp);
        foreach (string ip in connectedPlayers.Keys)
        {
            if (playerIp != ip && current.isInSameScene(connectedPlayers[ip]))
            {
                // Send this player's attack
                Send(ip, getEffectPacket(current, effect), NetworkType.Effect);
            }
        }
    }

    private void receivePlayerEffect(string playerIp, byte[] data)
    {
        sendPlayerEffect(playerIp, data[0]);
    }

    private byte[] getEffectPacket(PlayerInfo player, byte effect)
    {
        List<byte> bytes = addPlayerNameToData(player.name);
        bytes.Add(effect);
        return bytes.ToArray();
    }

    // Player impact effects

    private void receivePlayerImpact(string playerIp, byte[] data)
    {
        if (data.Length != 15)
            return;

        PlayerInfo current = getCurrentPlayer(playerIp);
        foreach (string ip in connectedPlayers.Keys)
        {
            if (playerIp != ip && current.isInSameScene(connectedPlayers[ip]))
            {
                List<byte> bytes = addPlayerNameToData(current.name);
                bytes.AddRange(data);
                Send(ip, bytes.ToArray(), NetworkType.PlayerImpact);
            }
        }
    }

    // Ping

    private void SendPing(string playerIp, float time)
    {
        var bytes = new List<byte>();
        bytes.AddRange(BitConverter.GetBytes(time));

        foreach (var player in getPlayers())
        {
            if (player.Key == playerIp)
                continue;

            string name = player.Value.name;
            ushort ping = player.Value.ping;

            bytes.Add((byte)Encoding.UTF8.GetByteCount(name));
            bytes.AddRange(Encoding.UTF8.GetBytes(name));
            bytes.AddRange(BitConverter.GetBytes(ping));
        }

        Send(playerIp, bytes.ToArray(), NetworkType.Ping);
    }

    private void ReceivePing(string playerIp, byte[] data)
    {
        float time = BitConverter.ToSingle(data, 0);
        ushort ping = BitConverter.ToUInt16(data, 4);

        PlayerInfo current = getCurrentPlayer(playerIp);
        current.ping = ping;

        SendPing(playerIp, time);
    }

    // Shared enemy death

    private void receivePlayerEnemyDeath(string playerIp, byte[] data)
    {
        if (data == null || data.Length == 0) return;
        try
        {
            string sceneName; string spawnPointId; int generation; long epoch;
            using (MemoryStream stream = new MemoryStream(data))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                sceneName = reader.ReadString(); spawnPointId = reader.ReadString();
                generation = reader.ReadInt32(); epoch = reader.ReadInt64(); long revision = reader.ReadInt64();
                if (stream.Position != stream.Length || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(spawnPointId) || generation < 0 || epoch < 0 || revision < 0) return;
            }
            PlayerInfo current = getCurrentPlayer(playerIp);
            if (current == null || current.sceneName != sceneName || !_sceneAuthority.IsHost(playerIp, sceneName, epoch))
            {
                Logger.Warn($"Rejected enemy death from non-authority or stale epoch: player={current?.name}, scene={sceneName}, epoch={epoch}");
                return;
            }
            // The dying enemy's number is how often it died before.
            _enemyDeaths[(sceneName, spawnPointId)] = generation + 1;
            // Host-committed deaths are world state and must reach players in every scene.
            foreach (string ip in connectedPlayers.Keys)
                if (playerIp != ip) Send(ip, data, NetworkType.EnemyDeath);
        }
        catch (Exception ex) { Logger.Warn($"Ignored malformed enemy death packet: {ex.GetType().Name}: {ex.Message}"); }
    }

    // Every client counts an enemy's deaths to tell its lives apart and refuses messages about another life.
    // A new player missed the earlier ones. Sent even when empty: enemies already loaded then start over too.
    private void SendEnemyDeathCounts(string playerIp)
    {
        const int EntriesPerMessage = 100;
        int sent = 0;
        do
        {
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                List<KeyValuePair<(string scene, string enemy), int>> entries = _enemyDeaths.Skip(sent).Take(EntriesPerMessage).ToList();
                writer.Write(entries.Count);
                foreach (KeyValuePair<(string scene, string enemy), int> entry in entries)
                {
                    writer.Write(entry.Key.scene); writer.Write(entry.Key.enemy); writer.Write(entry.Value);
                }
                Send(playerIp, stream.ToArray(), NetworkType.EnemyDeathCounts);
            }
            sent += EntriesPerMessage;
        }
        while (sent < _enemyDeaths.Count);
    }

    // The scene host's list of living and dead enemies, for one player who has just entered.
    private void receivePlayerEnemyRoster(string playerIp, byte[] data)
    {
        string targetName; string sceneName; long epoch;
        using (MemoryStream stream = new MemoryStream(data))
        using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
        {
            targetName = reader.ReadString(); sceneName = reader.ReadString(); epoch = reader.ReadInt64();
        }
        PlayerInfo sender = getCurrentPlayer(playerIp);
        if (sender.sceneName != sceneName || !_sceneAuthority.IsHost(playerIp, sceneName, epoch))
        {
            Logger.Warn($"Rejected enemy roster from non-authority or stale epoch: player={sender.name}, scene={sceneName}, epoch={epoch}");
            return;
        }
        List<byte> routed = addPlayerNameToData(sender.name);
        routed.AddRange(data);
        foreach (KeyValuePair<string, PlayerInfo> pair in connectedPlayers)
            if (pair.Key != playerIp && pair.Value.name == targetName && pair.Value.sceneName == sceneName)
                Send(pair.Key, routed.ToArray(), NetworkType.EnemyRoster);
    }

    // A follower reports the resolved local hit; the server routes it only to the assigned scene host.
    private void receivePlayerEnemyDamageReport(string playerIp, byte[] data)
    {
        if (data == null || data.Length == 0) return;
        try
        {
            string sceneName; long epoch; long observedRevision; string spawnPointId; string hitId; int generation; float damage; byte orientation;
            using (MemoryStream stream = new MemoryStream(data))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                sceneName = reader.ReadString(); spawnPointId = reader.ReadString(); generation = reader.ReadInt32();
                epoch = reader.ReadInt64(); observedRevision = reader.ReadInt64(); hitId = reader.ReadString(); damage = reader.ReadSingle(); reader.ReadString(); byte damageType = reader.ReadByte(); orientation = reader.ReadByte();
                if (damageType > 5) return;
                if (stream.Position != stream.Length || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(spawnPointId) ||
                    generation < 0 || epoch < 0 || observedRevision < 0 || string.IsNullOrEmpty(hitId) || damage <= 0f || float.IsNaN(damage) ||
                    float.IsInfinity(damage) || orientation > 1) return;
            }
            PlayerInfo sender = getCurrentPlayer(playerIp);
            if (sender == null || sender.sceneName != sceneName || !_sceneAuthority.TryGetHost(sceneName, out string hostIp, out long currentEpoch) || currentEpoch != epoch)
            {
                Logger.Warn($"Rejected enemy damage report from wrong scene or stale epoch: player={sender?.name}, scene={sceneName}, epoch={epoch}");
                return;
            }
            if (hostIp == playerIp) return;
            List<byte> routed = addPlayerNameToData(sender.name);
            routed.AddRange(data);
            Send(hostIp, routed.ToArray(), NetworkType.EnemyDamageReport);
        }
        catch (Exception ex) { Logger.Warn($"Ignored malformed enemy damage report: {ex.GetType().Name}: {ex.Message}"); }
    }
    // A guest's parry/execution state for an enemy (0 normal, 1 parried, 2 executable) is routed
    // only to the assigned scene host, which mirrors it if that enemy supports two-way parry.
    private void receivePlayerEnemyStateReport(string playerIp, byte[] data)
    {
        if (data == null || data.Length == 0) return;
        try
        {
            string sceneName; string spawnPointId; int generation; long epoch; long observedRevision; byte state; byte orientation;
            using (MemoryStream stream = new MemoryStream(data))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                sceneName = reader.ReadString(); spawnPointId = reader.ReadString();
                generation = reader.ReadInt32(); epoch = reader.ReadInt64(); observedRevision = reader.ReadInt64();
                state = reader.ReadByte(); orientation = reader.ReadByte();
                if (stream.Position != stream.Length || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(spawnPointId) ||
                    generation < 0 || epoch < 0 || observedRevision < 0 || state > 2 || orientation > 1) return;
            }

            PlayerInfo sender = getCurrentPlayer(playerIp);
            if (sender == null || sender.sceneName != sceneName ||
                !_sceneAuthority.TryGetHost(sceneName, out string hostIp, out long currentEpoch) || currentEpoch != epoch)
            {
                Logger.Warn($"Rejected enemy combat-state report from wrong scene or stale epoch: player={sender?.name}, scene={sceneName}, epoch={epoch}");
                return;
            }
            if (hostIp == playerIp) return;
            List<byte> routed = addPlayerNameToData(sender.name);
            routed.AddRange(data);
            Send(hostIp, routed.ToArray(), NetworkType.EnemyStateReport);
        }
        catch (Exception ex) { Logger.Warn($"Ignored malformed enemy combat-state report: {ex.GetType().Name}: {ex.Message}"); }
    }

    // A player who consumes a WheelCarrier execution tells every other player in the room.
    // This is presentation only: the authoritative death still travels through EnemyDeath.
    private void receivePlayerEnemyExecutionStarted(string playerIp, byte[] data)
    {
        if (data == null || data.Length == 0) return;
        try
        {
            string sceneName; string spawnPointId; int generation; long epoch; byte side;
            using (MemoryStream stream = new MemoryStream(data))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                sceneName = reader.ReadString(); spawnPointId = reader.ReadString();
                generation = reader.ReadInt32(); epoch = reader.ReadInt64(); side = reader.ReadByte();
                if (stream.Position != stream.Length || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(spawnPointId) ||
                    generation < 0 || epoch < 0 || side > 2) return;
            }

            PlayerInfo sender = getCurrentPlayer(playerIp);
            if (sender == null || sender.sceneName != sceneName ||
                !_sceneAuthority.TryGetHost(sceneName, out string hostIp, out long currentEpoch) || currentEpoch != epoch)
            {
                Logger.Warn($"Rejected WheelCarrier execution from wrong scene or stale epoch: player={sender?.name}, scene={sceneName}, epoch={epoch}");
                return;
            }

            // Either role can execute, so this is not authority filtered; it only has to
            // reach the other players who are in the same room and can see the enemy.
            List<byte> routed = addPlayerNameToData(sender.name);
            routed.AddRange(data);
            byte[] packet = routed.ToArray();
            foreach (string ip in connectedPlayers.Keys)
            {
                if (ip == playerIp) continue;
                PlayerInfo other = connectedPlayers[ip];
                if (other == null || other.sceneName != sceneName) continue;
                Send(ip, packet, NetworkType.EnemyExecutionStarted);
            }
        }
        catch (Exception ex) { Logger.Warn($"Ignored malformed WheelCarrier execution packet: {ex.GetType().Name}: {ex.Message}"); }
    }

    // Debug enemy spawning: the server assigns the shared ID and tells every player in the room,
    // the requester included, to create the same instance. Clear is relayed the same way.
    private void receivePlayerEnemyDebugSpawn(string playerIp, byte[] data)
    {
        if (data == null || data.Length == 0) return;
        try
        {
            byte op; string sceneName; string target = null; float x = 0f, y = 0f;
            using (MemoryStream stream = new MemoryStream(data))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                op = reader.ReadByte();
                sceneName = reader.ReadString();
                if (op == 0)
                {
                    target = reader.ReadString(); x = reader.ReadSingle(); y = reader.ReadSingle();
                }
                else if (op != 1) return;
                if (stream.Position != stream.Length || string.IsNullOrEmpty(sceneName)) return;
            }
            if (op == 0 && (!IsValidDebugTarget(target) || float.IsNaN(x) || float.IsInfinity(x) || float.IsNaN(y) || float.IsInfinity(y))) return;

            PlayerInfo sender = getCurrentPlayer(playerIp);
            if (sender == null || string.IsNullOrEmpty(sender.name) || sender.sceneName != sceneName)
            {
                Logger.Warn($"Rejected debug enemy {(op == 0 ? "spawn" : "clear")} from wrong scene: player={sender?.name}, scene={sceneName}");
                return;
            }

            List<byte> routed = addPlayerNameToData(sender.name);
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(op);
                writer.Write(sceneName);
                if (op == 0)
                {
                    long sequence = System.Threading.Interlocked.Increment(ref _debugSpawnSequence);
                    string id = "DEBUG|" + sequence + "|" + target;
                    writer.Write(id); writer.Write(target); writer.Write(x); writer.Write(y);
                    Logger.Info($"Debug enemy spawn {id} in {sceneName} requested by {sender.name}");
                }
                else Logger.Info($"Debug enemy clear in {sceneName} requested by {sender.name}");
                routed.AddRange(stream.ToArray());
            }

            byte[] packet = routed.ToArray();
            foreach (string ip in connectedPlayers.Keys)
            {
                PlayerInfo other = connectedPlayers[ip];
                if (other != null && other.sceneName == sceneName)
                    Send(ip, packet, NetworkType.EnemyDebugSpawn);
            }
        }
        catch (Exception ex) { Logger.Warn($"Ignored malformed debug enemy spawn packet: {ex.GetType().Name}: {ex.Message}"); }
    }

    private static bool IsValidDebugTarget(string target)
    {
        if (string.IsNullOrEmpty(target) || target.Length > 64) return false;
        foreach (char c in target)
            if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))) return false;
        return true;
    }

    // Shared enemy health delta

    private void receivePlayerEnemyHealth(string playerIp, byte[] data)
    {
        if (data == null || data.Length == 0)
            return;

        try
        {
            string sceneName;
            using (MemoryStream stream = new MemoryStream(data))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                sceneName = reader.ReadString();
                string spawnPointId = reader.ReadString();
                int generation = reader.ReadInt32();
                float damage = reader.ReadSingle();
                if (stream.Position != stream.Length || string.IsNullOrEmpty(spawnPointId) || generation < 0 ||
                    damage <= 0f || float.IsNaN(damage) || float.IsInfinity(damage))
                    return;
            }

            PlayerInfo current = getCurrentPlayer(playerIp);
            if (current == null || string.IsNullOrEmpty(sceneName) || current.sceneName != sceneName)
                return;

            foreach (string ip in connectedPlayers.Keys)
            {
                if (playerIp != ip && current.isInSameScene(connectedPlayers[ip]) && connectedPlayers[ip].sceneName == sceneName)
                    Send(ip, data, NetworkType.EnemyHealth);
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"Ignored malformed enemy health packet: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void receivePlayerEnemyHit(string playerIp, byte[] data)
    {
        try
        {
            string sceneName; long epoch;
            using (MemoryStream stream = new MemoryStream(data))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                sceneName = reader.ReadString(); string spawnPointId = reader.ReadString();
                int generation = reader.ReadInt32(); epoch = reader.ReadInt64(); long revision = reader.ReadInt64(); string hitSourcePlayerName = reader.ReadString(); byte damageType = reader.ReadByte(); byte orientation = reader.ReadByte();
                if (stream.Position != stream.Length || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(spawnPointId) ||
                    generation < 0 || epoch < 0 || revision < 0 || string.IsNullOrEmpty(hitSourcePlayerName) || damageType > 5 || orientation > 1) return;
            }
            PlayerInfo sender = getCurrentPlayer(playerIp);
            if (sender == null || sender.sceneName != sceneName || !_sceneAuthority.IsHost(playerIp, sceneName, epoch))
            {
                Logger.Warn($"Rejected enemy hit cue from non-authority or stale epoch: player={sender?.name}, scene={sceneName}, epoch={epoch}");
                return;
            }
            List<byte> routed = addPlayerNameToData(sender.name);
            routed.AddRange(data);
            foreach (string ip in connectedPlayers.Keys)
                if (playerIp != ip && connectedPlayers[ip] != null && connectedPlayers[ip].sceneName == sceneName)
                    Send(ip, routed.ToArray(), NetworkType.EnemyHit);
        }
        catch (Exception ex) { Logger.Warn($"Ignored malformed enemy hit packet: {ex.GetType().Name}: {ex.Message}"); }
    }

    private void receivePlayerEnemyPosition(string playerIp, byte[] data)
    {
        try
        {
            string sceneName;
            long epoch;
            using (MemoryStream stream = new MemoryStream(data))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                sceneName = reader.ReadString(); string spawnPointId = reader.ReadString();
                int generation = reader.ReadInt32(); epoch = reader.ReadInt64(); long revision = reader.ReadInt64();
                float x = reader.ReadSingle(); float y = reader.ReadSingle(); float z = reader.ReadSingle();
                byte orientation = reader.ReadByte(); byte state = reader.ReadByte(); byte specialState = reader.ReadByte(); bool walking = reader.ReadBoolean();
                float currentHealth = reader.ReadSingle();
                if (stream.Position != stream.Length || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(spawnPointId) || generation < 0 || epoch < 0 || revision < 0 ||
                    orientation > 1 || state > 4 || currentHealth <= 0f || float.IsNaN(currentHealth) || float.IsInfinity(currentHealth) ||
                    float.IsNaN(x) || float.IsInfinity(x) || float.IsNaN(y) || float.IsInfinity(y) || float.IsNaN(z) || float.IsInfinity(z)) return;
            }
            PlayerInfo current = getCurrentPlayer(playerIp);
            if (current == null || current.sceneName != sceneName || !_sceneAuthority.IsHost(playerIp, sceneName, epoch))
            {
                Logger.Warn($"Rejected enemy position from non-authority or stale epoch: player={current?.name}, scene={sceneName}, epoch={epoch}");
                return;
            }
            foreach (string ip in connectedPlayers.Keys)
                if (playerIp != ip && current.isInSameScene(connectedPlayers[ip]) && connectedPlayers[ip].sceneName == sceneName)
                    Send(ip, data, NetworkType.EnemyPosition);
        }
        catch (Exception ex) { Logger.Warn($"Ignored malformed enemy position packet: {ex.GetType().Name}: {ex.Message}"); }
    }


    // Shared diagnostics are relayed independently of scene and enemy authority.
    // Every batch is timestamped by the server's monotonic session clock before
    // it reaches the currently assigned collector.
    private void BroadcastDiagnosticCollectorAssignment()
    {
        string collectorIp;
        string collectorName;
        string sessionId;
        long serverElapsedMilliseconds;

        lock (_diagnosticLock)
        {
            collectorIp = _diagnosticCollectorIp;
            sessionId = _diagnosticSessionId;
            serverElapsedMilliseconds = _diagnosticSessionClock == null ? 0 : _diagnosticSessionClock.ElapsedMilliseconds;
        }

        collectorName = !string.IsNullOrEmpty(collectorIp) && connectedPlayers.ContainsKey(collectorIp)
            ? connectedPlayers[collectorIp].name
            : string.Empty;

        using (MemoryStream stream = new MemoryStream())
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
        {
            writer.Write(sessionId ?? string.Empty);
            writer.Write(collectorName);
            writer.Write(serverElapsedMilliseconds);
            byte[] packet = stream.ToArray();

            foreach (string ip in connectedPlayers.Keys)
                Send(ip, packet, NetworkType.DiagnosticControl);
        }

        Logger.Info($"Shared diagnostic collector assigned: {collectorName}");
    }

    private void AssignDiagnosticCollector()
    {
        string nextCollector = null;
        foreach (string ip in _connectionOrder)
        {
            if (connectedPlayers.ContainsKey(ip))
            {
                nextCollector = ip;
                break;
            }
        }

        lock (_diagnosticLock)
            _diagnosticCollectorIp = nextCollector;

        BroadcastDiagnosticCollectorAssignment();
        ReplayDiagnosticHistory();
    }

    private void ReplayDiagnosticHistory()
    {
        string collectorIp;
        List<byte[]> history;
        lock (_diagnosticLock)
        {
            collectorIp = _diagnosticCollectorIp;
            history = new List<byte[]>(_diagnosticHistory);
        }

        if (string.IsNullOrEmpty(collectorIp) || !connectedPlayers.ContainsKey(collectorIp))
            return;

        foreach (byte[] packet in history)
            Send(collectorIp, packet, NetworkType.DiagnosticBatch);
    }

    private void receiveDiagnosticBatch(string playerIp, byte[] data)
    {
        if (data == null || data.Length == 0 || data.Length > 8192 || !connectedPlayers.ContainsKey(playerIp))
            return;

        string collectorIp;
        string sessionId;
        long serverElapsedMilliseconds;
        long relaySequence;

        lock (_diagnosticLock)
        {
            collectorIp = _diagnosticCollectorIp;
            sessionId = _diagnosticSessionId;
            serverElapsedMilliseconds = _diagnosticSessionClock == null ? 0 : _diagnosticSessionClock.ElapsedMilliseconds;
            relaySequence = ++_diagnosticRelaySequence;
        }

        if (string.IsNullOrEmpty(collectorIp) || !connectedPlayers.ContainsKey(collectorIp))
            return;

        PlayerInfo source = connectedPlayers[playerIp];
        byte[] relayPacket;
        using (MemoryStream stream = new MemoryStream())
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
        {
            writer.Write(sessionId ?? string.Empty);
            writer.Write(serverElapsedMilliseconds);
            writer.Write(relaySequence);
            writer.Write(source.name);
            writer.Write(data.Length);
            writer.Write(data);
            relayPacket = stream.ToArray();
        }

        lock (_diagnosticLock)
        {
            _diagnosticHistory.Enqueue(relayPacket);
            while (_diagnosticHistory.Count > DiagnosticHistoryLimit)
                _diagnosticHistory.Dequeue();
        }

        Send(collectorIp, relayPacket, NetworkType.DiagnosticBatch);
    }

    // Relay authoritative WheelCarrier attacks to every peer in the same scene.
    private void receivePlayerEnemyAttack(string playerIp, byte[] data)
    {
        try
        {
            string sceneName;
            long epoch;
            using (MemoryStream stream = new MemoryStream(data))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                sceneName = reader.ReadString();
                string spawnPointId = reader.ReadString();
                int generation = reader.ReadInt32();
                epoch = reader.ReadInt64(); long revision = reader.ReadInt64();
                byte orientation = reader.ReadByte();
                if (stream.Position != stream.Length || string.IsNullOrEmpty(sceneName) ||
                    string.IsNullOrEmpty(spawnPointId) || generation < 0 || epoch < 0 || revision < 0 || orientation > 1) return;
            }

            PlayerInfo sender = getCurrentPlayer(playerIp);
            if (sender == null || sender.sceneName != sceneName || !_sceneAuthority.IsHost(playerIp, sceneName, epoch))
            {
                Logger.Warn($"Rejected enemy attack from non-authority or stale epoch: player={sender?.name}, scene={sceneName}, epoch={epoch}");
                return;
            }

            foreach (KeyValuePair<string, PlayerInfo> pair in connectedPlayers)
            {
                PlayerInfo peer = pair.Value;
                if (pair.Key != playerIp && peer != null && peer.sceneName == sceneName)
                {
                    List<byte> packet = addPlayerNameToData(sender.name);
                    packet.AddRange(data);
                    Send(pair.Key, packet.ToArray(), NetworkType.EnemyAttack);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"Ignored malformed enemy attack packet: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // A chasing head spawned by the scene host's head thrower, relayed to the other players in the scene.
    private void receivePlayerEnemyHeadSpawn(string playerIp, byte[] data)
    {
        try
        {
            string sceneName;
            long epoch;
            using (MemoryStream stream = new MemoryStream(data))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                sceneName = reader.ReadString();
                string throwerId = reader.ReadString();
                int generation = reader.ReadInt32();
                epoch = reader.ReadInt64();
                string headId = reader.ReadString();
                float x = reader.ReadSingle(); float y = reader.ReadSingle();
                if (stream.Position != stream.Length || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(throwerId) ||
                    string.IsNullOrEmpty(headId) || generation < 0 || epoch < 0) return;
            }

            PlayerInfo sender = getCurrentPlayer(playerIp);
            if (sender == null || sender.sceneName != sceneName || !_sceneAuthority.IsHost(playerIp, sceneName, epoch))
            {
                Logger.Warn($"Rejected head spawn from non-authority or stale epoch: player={sender?.name}, scene={sceneName}, epoch={epoch}");
                return;
            }

            foreach (KeyValuePair<string, PlayerInfo> pair in connectedPlayers)
            {
                PlayerInfo peer = pair.Value;
                if (pair.Key != playerIp && peer != null && peer.sceneName == sceneName)
                {
                    List<byte> packet = addPlayerNameToData(sender.name);
                    packet.AddRange(data);
                    Send(pair.Key, packet.ToArray(), NetworkType.EnemyHeadSpawn);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"Ignored malformed head spawn packet: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // An object an enemy dropped: spawns come from the scene host only, breaks from any player in the scene.
    private void receivePlayerEnemyPropEvent(string playerIp, byte[] data)
    {
        try
        {
            string sceneName;
            long epoch;
            byte op;
            using (MemoryStream stream = new MemoryStream(data))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                sceneName = reader.ReadString();
                string ownerId = reader.ReadString();
                int generation = reader.ReadInt32();
                epoch = reader.ReadInt64();
                op = reader.ReadByte();
                int index = reader.ReadInt32();
                float x = reader.ReadSingle(); float y = reader.ReadSingle();
                if (stream.Position != stream.Length || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(ownerId) ||
                    generation < 0 || epoch < 0 || op > 2 || index <= 0) return;
            }

            PlayerInfo sender = getCurrentPlayer(playerIp);
            if (sender == null || sender.sceneName != sceneName || (op == 0 && !_sceneAuthority.IsHost(playerIp, sceneName, epoch)))
            {
                Logger.Warn($"Rejected enemy prop event: player={sender?.name}, scene={sceneName}, op={op}, epoch={epoch}");
                return;
            }

            foreach (KeyValuePair<string, PlayerInfo> pair in connectedPlayers)
            {
                PlayerInfo peer = pair.Value;
                if (pair.Key != playerIp && peer != null && peer.sceneName == sceneName)
                {
                    List<byte> packet = addPlayerNameToData(sender.name);
                    packet.AddRange(data);
                    Send(pair.Key, packet.ToArray(), NetworkType.EnemyPropEvent);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"Ignored malformed enemy prop packet: {ex.GetType().Name}: {ex.Message}");
        }
    }


    // Co-op death. The server is the one place that sees every state in order, so it alone decides
    // a game over and whether a revive still counts.

    private void receivePlayerLife(string playerIp, byte[] data)
    {
        if (data == null || data.Length == 0 || !connectedPlayers.TryGetValue(playerIp, out PlayerInfo current))
            return;

        switch ((LifeOp)data[0])
        {
            case LifeOp.State:
                if (data.Length != 3 || data[1] > (byte)PlayerLifeState.Stuck) return;
                current.inBossFight = data[2] != 0;
                SetLifeState(playerIp, (PlayerLifeState)data[1]);
                CheckGameOver();
                BroadcastHost();
                PullIntoRunningFight(playerIp);
                break;

            case LifeOp.BossEntry:
                EnterBossRoom(playerIp, data);
                break;

            case LifeOp.Gather:
                // To everyone else: a teammate still loading into the room is not listed there yet.
                if (data.Length < 2 || current.lifeState != PlayerLifeState.Alive) return;
                byte[] place = new byte[data.Length - 1];
                Array.Copy(data, 1, place, 0, place.Length);
                foreach (string ip in connectedPlayers.Keys)
                {
                    if (ip != playerIp)
                        Send(ip, getLifePacket(current, LifeOp.Gather, place), NetworkType.PlayerLife);
                }
                break;

            case LifeOp.ReviveProgress:
                if (data.Length < 3 || !TryFindDownedTeammate(current, data, 2, out string progressIp)) return;
                Send(progressIp, getLifePacket(current, LifeOp.ReviveProgress, data[1]), NetworkType.PlayerLife);
                break;

            case LifeOp.Revive:
                // A reviver who went down before this arrived revives nobody.
                if (data.Length < 2 || current.lifeState != PlayerLifeState.Alive ||
                    !TryFindDownedTeammate(current, data, 1, out string targetIp)) return;
                Logger.Info($"{current.name} revived {connectedPlayers[targetIp].name}");
                SetLifeState(targetIp, PlayerLifeState.Alive);
                Send(targetIp, getLifePacket(current, LifeOp.Revive), NetworkType.PlayerLife);
                break;

            case LifeOp.Rest:
                foreach (string ip in new List<string>(connectedPlayers.Keys))
                {
                    if (connectedPlayers[ip].lifeState == PlayerLifeState.Stuck)
                        SetLifeState(ip, PlayerLifeState.Alive);
                    if (ip != playerIp)
                        Send(ip, getLifePacket(current, LifeOp.Rest), NetworkType.PlayerLife);
                }
                break;
        }
    }

    // The scene and request of the last boss room entry, for players who arrive during the fight.
    private string _bossScene;
    private byte[] _bossEntry;

    // Longest connected among those in the game: a player sitting in the main menu cannot press anything.
    private string HostIp => _connectionOrder.FirstOrDefault(ip =>
        connectedPlayers.TryGetValue(ip, out PlayerInfo player) && player.lifeState != PlayerLifeState.Absent)
        ?? _connectionOrder.FirstOrDefault();

    private void BroadcastHost()
    {
        if (HostIp == null || !connectedPlayers.TryGetValue(HostIp, out PlayerInfo host)) return;
        foreach (string ip in connectedPlayers.Keys)
            Send(ip, getLifePacket(host, LifeOp.Host), NetworkType.PlayerLife);
    }

    // Only the host, and only with every player alive and in the room before the boss (or in it).
    private void EnterBossRoom(string playerIp, byte[] data)
    {
        if (playerIp != HostIp || data.Length < 2) return;
        PlayerInfo host = connectedPlayers[playerIp];

        byte[] entry = new byte[data.Length - 1];
        Array.Copy(data, 1, entry, 0, entry.Length);
        string scene;
        using (MemoryStream stream = new MemoryStream(entry))
        using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            scene = reader.ReadString();

        foreach (PlayerInfo player in connectedPlayers.Values)
        {
            if (player.lifeState == PlayerLifeState.Absent) continue;
            if (player.lifeState != PlayerLifeState.Alive || (!host.isInSameScene(player) && player.sceneName != scene))
                return;
        }

        _bossScene = scene;
        _bossEntry = entry;
        Logger.Info($"{host.name} starts the boss fight in {scene}");
        foreach (KeyValuePair<string, PlayerInfo> pair in connectedPlayers)
        {
            if (pair.Value.lifeState == PlayerLifeState.Absent || pair.Value.sceneName == scene) continue;
            pair.Value.enteringBossRoom = true;
            Send(pair.Key, getLifePacket(host, LifeOp.BossEntry, entry), NetworkType.PlayerLife);
        }
    }

    // A player who joins or reconnects while a fight runs is brought to it.
    private void PullIntoRunningFight(string playerIp)
    {
        PlayerInfo current = connectedPlayers[playerIp];
        if (_bossEntry == null || current.lifeState != PlayerLifeState.Alive || current.sceneName == _bossScene) return;
        foreach (PlayerInfo other in connectedPlayers.Values)
        {
            if (other != current && other.inBossFight && other.sceneName == _bossScene)
            {
                current.enteringBossRoom = true;
                Send(playerIp, getLifePacket(other, LifeOp.BossEntry, _bossEntry), NetworkType.PlayerLife);
                return;
            }
        }
    }

    private bool TryFindDownedTeammate(PlayerInfo sender, byte[] data, int nameStart, out string targetIp)
    {
        string name = Encoding.UTF8.GetString(data, nameStart, data.Length - nameStart);
        foreach (KeyValuePair<string, PlayerInfo> pair in connectedPlayers)
        {
            if (pair.Value.name == name && pair.Value.lifeState == PlayerLifeState.Downed && sender.isInSameScene(pair.Value))
            {
                targetIp = pair.Key;
                return true;
            }
        }
        targetIp = null;
        return false;
    }

    private void SetLifeState(string playerIp, PlayerLifeState state)
    {
        PlayerInfo current = connectedPlayers[playerIp];
        if (current.lifeState != state)
            Logger.Info($"{current.name} is now {state}");
        current.lifeState = state;
        if (state != PlayerLifeState.Alive) current.enteringBossRoom = false;

        // Sent even when unchanged: it costs little and repairs a client that missed one.
        foreach (string ip in connectedPlayers.Keys)
        {
            if (ip != playerIp)
                Send(ip, getLifeStatePacket(current), NetworkType.PlayerLife);
        }
    }

    private static bool IsDown(PlayerInfo player) =>
        player.lifeState == PlayerLifeState.Downed || player.lifeState == PlayerLifeState.Stuck;

    private void CheckGameOver()
    {
        List<string> down = new List<string>();
        bool anyAlive = false;
        foreach (KeyValuePair<string, PlayerInfo> pair in connectedPlayers)
        {
            if (IsDown(pair.Value)) down.Add(pair.Key);
            else if (pair.Value.lifeState == PlayerLifeState.Alive) anyAlive = true;
        }
        if (down.Count == 0) return;

        if (anyAlive)
        {
            // Boss arenas: no giving up there, so everyone in the arena being down ends it for them,
            // even with a teammate alive elsewhere (who may be locked out of the fight).
            down = down.FindAll(ip => IsArenaLost(connectedPlayers[ip]));
            if (down.Count == 0) return;
        }

        Logger.Info($"Game over for {down.Count} player(s)");
        foreach (string ip in down)
        {
            PlayerInfo player = connectedPlayers[ip];
            player.inBossFight = false;
            SetLifeState(ip, PlayerLifeState.Alive);
            Send(ip, getLifePacket(player, LifeOp.GameOver), NetworkType.PlayerLife);
        }
    }

    private bool IsArenaLost(PlayerInfo downed)
    {
        if (!downed.inBossFight) return false;
        foreach (PlayerInfo other in connectedPlayers.Values)
        {
            if (other.lifeState != PlayerLifeState.Alive) continue;
            // A teammate who is still loading the room will be there to help.
            if (downed.isInSameScene(other) || (other.enteringBossRoom && downed.sceneName == _bossScene))
                return false;
        }
        return true;
    }

    private byte[] getLifePacket(PlayerInfo player, LifeOp op, params byte[] payload)
    {
        List<byte> bytes = addPlayerNameToData(player.name);
        bytes.Add((byte)op);
        bytes.AddRange(payload);
        return bytes.ToArray();
    }

    private byte[] getLifeStatePacket(PlayerInfo player) =>
        getLifePacket(player, LifeOp.State, (byte)player.lifeState);
}
