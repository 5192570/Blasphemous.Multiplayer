using Blasphemous.ModdingAPI;
using Blasphemous.Multiplayer.Client.Players;
using Blasphemous.Multiplayer.Client.ProgressSync;
using Blasphemous.Multiplayer.Client.PvP.Models;
using Blasphemous.Multiplayer.Common;
using Blasphemous.Multiplayer.Common.Enums;
using Framework.Managers;
using SimpleTCP;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.Network
{
    public class NetworkManager
    {
        private ConnectionStatus _connectionStatus = ConnectionStatus.Disconnected;
        private SimpleTcpClient _client;
        private string _serverIp = string.Empty;

        public bool IsConnected => _connectionStatus == ConnectionStatus.Connected && _client != null;
        public string ServerIP => _serverIp;

        private readonly List<byte> sendingQueue = new ();
        private readonly List<byte> receivingQueue = new ();
        private static readonly object datalock = new object();
        private float _nextDiagnosticFlush;

        // Connection

        public bool Connect(string server, int port, string room, string player, string password, byte team)
        {
            if (_connectionStatus != ConnectionStatus.Disconnected)
                return false;

            // A late packet of the previous connection would shift every message of this one.
            lock (datalock) receivingQueue.Clear();

            try
            {
                _client = new SimpleTcpClient();
                _client.Connect(server, port);
                _client.DataReceived += ReceiveMessage;
                _client.TcpClient.NoDelay = true;
            }
            catch (System.Net.Sockets.SocketException)
            {
                ModLog.Info("Failed to establish connection");
                OnConnect?.Invoke(false, RefusalType.Connection);
                return false;
            }

            OnConnectOld(server, room, player, password, team);
            return true;
        }

        public void Disconnect()
        {
            _client.Disconnect();
            OnDisconnect();
        }

        private void OnConnectOld(string ipAddress, string room, string player, string password, byte team)
        {
            ModLog.Info("Established basic connection");

            _connectionStatus = ConnectionStatus.Attempting;
            _serverIp = ipAddress;
            SendIntro(room, player, password, team);

            Main.Multiplayer.SetPlayerData(player, team);
        }

        private void OnDisconnect()
        {
            _connectionStatus = ConnectionStatus.Disconnected;
            _serverIp = string.Empty;
            _client = null;
            sendingQueue.Clear();
            lock (datalock) receivingQueue.Clear();
            SharedDiagnosticLogger.ResetSession();
            SceneAuthorityState.ResetSession();

            ModLog.Info("Disconnected from server");
            Main.Multiplayer.OnDisconnect();
        }

        // Server

        private void QueueMesssage(byte[] data, NetworkType type)
        {
            if (data == null || data.Length == 0 || _connectionStatus == ConnectionStatus.Disconnected) return;

            // The length would wrap around, and the receiver would misread everything after it.
            if (data.Length > ushort.MaxValue)
            {
                ModLog.Error($"Not sending a {type} message of {data.Length} bytes: too long");
                return;
            }

            List<byte> bytes = new();
            bytes.AddRange(BitConverter.GetBytes((ushort)data.Length));
            bytes.Add((byte)type);
            bytes.AddRange(data);

            sendingQueue.AddRange(bytes);
        }

        public void SendQueue()
        {
            if (_connectionStatus == ConnectionStatus.Disconnected || _client == null)
                return;

            // Flush normal gameplay traffic first. Shared diagnostics use a separate,
            // small write afterward so a burst of log entries cannot delay game packets.
            SendPendingQueue();

            if (Time.unscaledTime < _nextDiagnosticFlush)
                return;
            _nextDiagnosticFlush = Time.unscaledTime + 0.1f;

            byte[] diagnosticBatch = SharedDiagnosticLogger.TakeBatch();
            if (diagnosticBatch != null && _connectionStatus != ConnectionStatus.Disconnected)
            {
                QueueMesssage(diagnosticBatch, NetworkType.DiagnosticBatch);
                SendPendingQueue();
            }
        }

        private void SendPendingQueue()
        {
            if (sendingQueue.Count == 0 || _connectionStatus == ConnectionStatus.Disconnected || _client == null)
                return;

            try
            {
                _client.Write(sendingQueue.ToArray());
            }
            catch (System.IO.IOException)
            {
                OnDisconnect();
            }
            finally
            {
                sendingQueue.Clear();
            }
        }

        private void ReceiveDiagnosticControl(byte[] data)
        {
            try
            {
                using (MemoryStream stream = new MemoryStream(data))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    string sessionId = reader.ReadString();
                    string collectorName = reader.ReadString();
                    long serverElapsedMilliseconds = reader.ReadInt64();
                    if (stream.Position != stream.Length || string.IsNullOrEmpty(sessionId))
                        return;

                    bool isCollector = Main.Multiplayer != null &&
                        !string.IsNullOrEmpty(Main.Multiplayer.PlayerName) &&
                        Main.Multiplayer.PlayerName == collectorName;
                    SharedDiagnosticLogger.SetSession(sessionId, collectorName, isCollector, serverElapsedMilliseconds);
                }
            }
            catch (Exception ex)
            {
                ModLog.Warn($"[SharedDiag] Ignored malformed collector assignment: {ex.GetType().Name}: {ex.Message}");
            }
        }

        // Data should be formatted as length length type data
        private void ReceiveMessage(object sender, DataReceivedEventArgs message)
        {
            lock (datalock)
            {
                if (sender != _client) return;
                receivingQueue.AddRange(message.data);
            }
        }

        // TCP is a stream: a message can arrive in pieces. An incomplete one stays queued for the next frame.
        private bool TryTakeMessage(out NetworkType type, out byte[] data)
        {
            type = default;
            data = null;
            lock (datalock)
            {
                if (receivingQueue.Count < 3) return false;

                int length = receivingQueue[0] | (receivingQueue[1] << 8);
                if (receivingQueue.Count < 3 + length) return false;

                type = (NetworkType)receivingQueue[2];
                data = receivingQueue.GetRange(3, length).ToArray();
                receivingQueue.RemoveRange(0, 3 + length);
                return true;
            }
        }

        public void ProcessQueue()
        {
            // Each message is taken off the queue before it is handled, so a handler that throws loses only its own.
            while (TryTakeMessage(out NetworkType type, out byte[] data))
            {
                try
                {
                    ProcessMessage(type, data);
                }
                catch (Exception ex)
                {
                    ModLog.Error($"Failed to process a {type} message: {ex}");
                }
            }
        }

        private void ProcessMessage(NetworkType type, byte[] messageData)
        {
            switch (type)
            {
                case NetworkType.Position: ReceivePosition(messageData); break;
                case NetworkType.Animation: ReceiveAnimation(messageData); break;
                case NetworkType.Direction: ReceiveDirection(messageData); break;
                case NetworkType.EnterScene: ReceiveEnterScene(messageData); break;
                case NetworkType.LeaveScene: ReceiveLeaveScene(messageData); break;
                case NetworkType.Skin: ReceiveSkin(messageData); break;
                case NetworkType.Team: ReceiveTeam(messageData); break;
                case NetworkType.Connection: ReceiveConnection(messageData); break;
                case NetworkType.Intro: ReceiveIntro(messageData); break;
                case NetworkType.Progress: ReceiveProgress(messageData); break;
                case NetworkType.Attack: ReceiveAttack(messageData); break;
                case NetworkType.Effect: ReceiveEffect(messageData); break;
                case NetworkType.Ping: ReceivePing(messageData); break;
                case NetworkType.WorldReset: ReceiveWorldReset(messageData); break;
                case NetworkType.BreakableBroken: ReceiveBreakableBroken(messageData); break;
                case NetworkType.EnemyDeath: ReceiveEnemyDeath(messageData); break;
                case NetworkType.EnemyDeathCounts: ReceiveEnemyDeathCounts(messageData); break;
                case NetworkType.EnemyRoster: ReceiveEnemyRoster(messageData); break;
                case NetworkType.EnemyDamageReport: ReceiveEnemyDamageReport(messageData); break;
                case NetworkType.EnemyStateReport: ReceiveEnemyStateReport(messageData); break;
                case NetworkType.EnemyHit: ReceiveEnemyHit(messageData); break;
                case NetworkType.EnemyPosition: ReceiveEnemyPosition(messageData); break;
                case NetworkType.PlayerImpact: ReceivePlayerImpact(messageData); break;
                case NetworkType.EnemyAttack: ReceiveEnemyAttack(messageData); break;
                case NetworkType.EnemyExecutionStarted: ReceiveEnemyExecutionStarted(messageData); break;
                case NetworkType.EnemyDebugSpawn: ReceiveEnemyDebugSpawn(messageData); break;
                case NetworkType.EnemyHeadSpawn: ReceiveEnemyHeadSpawn(messageData); break;
                case NetworkType.EnemyPropEvent: ReceiveEnemyPropEvent(messageData); break;
                case NetworkType.DiagnosticControl: ReceiveDiagnosticControl(messageData); break;
                case NetworkType.DiagnosticBatch: SharedDiagnosticLogger.ReceiveMergedBatch(messageData); break;
                case NetworkType.SceneAuthority: ReceiveSceneAuthority(messageData); break;
                case NetworkType.PlayerLife: ReceivePlayerLife(messageData); break;
            }
        }

        private int ExtractNameFromData(byte[] data, out string name)
        {
            byte nameLength = data[0];
            name = Encoding.UTF8.GetString(data, 1, nameLength);
            return nameLength + 1;
        }

        private void ReceiveSceneAuthority(byte[] data)
        {
            try
            {
                using (MemoryStream stream = new MemoryStream(data))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    string sceneName = reader.ReadString();
                    string hostName = reader.ReadString();
                    long epoch = reader.ReadInt64();
                    if (stream.Position != stream.Length || string.IsNullOrEmpty(sceneName) || epoch < 0)
                        return;

                    SceneAuthorityState.Receive(sceneName, hostName, epoch);
                }
            }
            catch (Exception ex)
            {
                ModLog.Warn($"Ignored malformed scene authority packet: {ex.GetType().Name}: {ex.Message}");
            }
        }

        // Position

        public void SendPosition(Vector2 position)
        {
            List<byte> bytes = new();
            bytes.AddRange(BitConverter.GetBytes(position.x));
            bytes.AddRange(BitConverter.GetBytes(position.y));
            QueueMesssage(bytes.ToArray(), NetworkType.Position);
        }

        private void ReceivePosition(byte[] data)
        {
            int startIdx = ExtractNameFromData(data, out string playerName);
            float xpos = BitConverter.ToSingle(data, startIdx);
            float ypos = BitConverter.ToSingle(data, startIdx + 4);

            Main.Multiplayer.OtherPlayerManager.ReceivePosition(playerName, new Vector2(xpos, ypos));
        }
        
        // Animation

        public void SendAnimation(byte animation)
        {
            QueueMesssage(new byte[] { animation }, NetworkType.Animation);
        }

        private void ReceiveAnimation(byte[] data)
        {
            int startIdx = ExtractNameFromData(data, out string playerName);
            byte animation = data[startIdx];

            Main.Multiplayer.OtherPlayerManager.ReceiveAnimation(playerName, animation);
        }

        // Direction

        public void SendDirection(bool direction)
        {
            QueueMesssage(BitConverter.GetBytes(direction), NetworkType.Direction);
        }

        private void ReceiveDirection(byte[] data)
        {
            int startIdx = ExtractNameFromData(data, out string playerName);
            bool directon = BitConverter.ToBoolean(data, startIdx);

            Main.Multiplayer.OtherPlayerManager.ReceiveDirection(playerName, directon);
        }

        // Enter scene

        public void SendEnterScene(string sceneName)
        {
            QueueMesssage(Encoding.UTF8.GetBytes(sceneName), NetworkType.EnterScene);
        }

        private void ReceiveEnterScene(byte[] data)
        {
            int startIdx = ExtractNameFromData(data, out string playerName);
            string scene = Encoding.UTF8.GetString(data, startIdx, data.Length - startIdx);

            Main.Multiplayer.OtherPlayerManager.ReceiveEnterScene(playerName, scene);
        }

        // Leave scene

        public void SendLeaveScene()
        {
            QueueMesssage(new byte[] { 0 }, NetworkType.LeaveScene);
        }

        private void ReceiveLeaveScene(byte[] data)
        {
            string playerName = Encoding.UTF8.GetString(data);

            Main.Multiplayer.OtherPlayerManager.ReceiveLeaveScene(playerName);
        }

        // Skin

        public void SendSkin(string skinName)
        {
            if (string.IsNullOrEmpty(skinName))
            {
                ModLog.Error("Skin name is invalid");
                skinName = "PENITENT_DEFAULT";
            }

            bool originalSkin = PlayerStatus.IsOriginalSkin(skinName);
            List<byte> bytes = new ();

            if (originalSkin)
            {
                bytes.Add(0);
                bytes.AddRange(Encoding.UTF8.GetBytes(skinName));
            }
            else
            {
                bytes.Add(1);
                bytes.AddRange(Core.ColorPaletteManager.GetColorPaletteById(skinName).texture.EncodeToPNG());
            }

            QueueMesssage(bytes.ToArray(), NetworkType.Skin);
        }

        private void ReceiveSkin(byte[] data)
        {
            int startIdx = ExtractNameFromData(data, out string playerName);

            PlayerStatus player = Main.Multiplayer.OtherPlayerManager.FindConnectedPlayer(playerName);
            if (player == null) return;

            bool originalSkin = data[startIdx] == 0;
            if (originalSkin)
            {
                string skinName = Encoding.UTF8.GetString(data, startIdx + 1, data.Length - startIdx - 1);
                player.SetSkinTexture(skinName);
            }
            else
            {
                byte[] skinData = new byte[data.Length - startIdx - 1];
                for (int i = 0; i < skinData.Length; i++)
                {
                    skinData[i] = data[startIdx + 1 + i];
                }
                player.SetSkinTexture(skinData);
            }
        }

        // Team

        public void SendTeam(byte team)
        {
            QueueMesssage(new byte[] { team }, NetworkType.Team);
        }

        private void ReceiveTeam(byte[] data)
        {
            int startIdx = ExtractNameFromData(data, out string playerName);
            byte team = data[startIdx];

            Main.Multiplayer.OtherPlayerManager.ReceiveTeam(playerName, team);
        }

        // Connection

        public void SendConnection()
        {
            // A client will never send a player connection, this is only sent by the server
        }

        private void ReceiveConnection(byte[] data)
        {
            int startIdx = ExtractNameFromData(data, out string playerName);
            bool connected = BitConverter.ToBoolean(data, startIdx);

            if (connected)
            {
                // Add this player to the list of connected players
                Main.Multiplayer.OtherPlayerManager.AddConnectedPlayer(playerName);
            }
            else
            {
                // Remove this player from the list of connected players
                Main.Multiplayer.OtherPlayerManager.ReceiveLeaveScene(playerName);
                Main.Multiplayer.OtherPlayerManager.RemoveConnectedPlayer(playerName);
            }
            Main.Multiplayer.NotificationManager.DisplayNotification(
                $"{playerName} {Main.Multiplayer.LocalizationHandler.Localize(connected ? "join" : "leave")}");
        }

        // Intro

        public void SendIntro(string room, string player, string password, byte team)
        {
            var bytes = new List<byte>();
            bytes.Add(Protocol.VERSION);

            bytes.Add((byte)Encoding.UTF8.GetByteCount(room));
            bytes.AddRange(Encoding.UTF8.GetBytes(room));

            bytes.Add((byte)Encoding.UTF8.GetByteCount(player));
            bytes.AddRange(Encoding.UTF8.GetBytes(player));

            bytes.Add((byte)Encoding.UTF8.GetByteCount(password));
            if (password.Length > 0)
                bytes.AddRange(Encoding.UTF8.GetBytes(password));

            bytes.Add(team);

            QueueMesssage(bytes.ToArray(), NetworkType.Intro);
        }

        private void ReceiveIntro(byte[] data)
        {
            RefusalType response = (RefusalType)data[0];
            bool success = response == RefusalType.Accepted;

            ModLog.Info($"Established full connection (Success: {success})");

            if (success)
            {
                // Successfully connected and can sync data now
                _connectionStatus = ConnectionStatus.Connected;
            }
            else
            {
                // Rejected from server
                Disconnect();
            }

            OnConnect?.Invoke(success, response);
        }

        // Progress

        public void SendProgress(ProgressUpdate progress)
        {
            if (!progress.ShouldSyncProgress(Main.Multiplayer.config))
                return;

            List<byte> bytes = new ();
            bytes.Add((byte)progress.Type);
            bytes.Add(progress.Value);
            bytes.AddRange(Encoding.UTF8.GetBytes(progress.Id));

            QueueMesssage(bytes.ToArray(), NetworkType.Progress);
        }

        private void ReceiveProgress(byte[] data)
        {
            int startIdx = ExtractNameFromData(data, out string playerName);
            ProgressType progressType = (ProgressType)data[startIdx];
            byte progressValue = data[startIdx + 1];
            string progressId = Encoding.UTF8.GetString(data, startIdx + 2, data.Length - startIdx - 2);

            ProgressUpdate progress = new ProgressUpdate(progressId, progressType, progressValue);
            Main.Multiplayer.ProgressManager.ReceiveProgress(progress);
            Main.Multiplayer.ProcessRecievedStat(playerName, progress);

            if (playerName != "*")
                Main.Multiplayer.NotificationManager.DisplayProgressNotification(playerName, progress);
        }

        // Attack

        public void SendAttack(string hitPlayerName, AttackType attackType, byte damageAmount)
        {
            List<byte> bytes = new ();
            bytes.Add((byte)attackType);
            bytes.Add(damageAmount);
            bytes.AddRange(Encoding.UTF8.GetBytes(hitPlayerName));

            QueueMesssage(bytes.ToArray(), NetworkType.Attack);
        }

        private void ReceiveAttack(byte[] data)
        {
            int startIdx = ExtractNameFromData(data, out string attackerName);
            AttackType attackType = (AttackType)data[startIdx];
            byte damageAmount = data[startIdx + 1];
            string receiverName = Encoding.UTF8.GetString(data, startIdx + 2, data.Length - startIdx - 2);

            Main.Multiplayer.AttackManager.ReceiveAttack(attackerName, receiverName, attackType, damageAmount);
        }

        // Shared decor breakables

        public void SendBreakableBroken(string sceneName, string objectName, Vector2 position, bool flipX)
        {
            if (!IsConnected || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(objectName)) return;
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(sceneName); writer.Write(objectName); writer.Write(position.x); writer.Write(position.y); writer.Write(flipX);
                QueueMesssage(stream.ToArray(), NetworkType.BreakableBroken);
            }
        }

        private void ReceiveBreakableBroken(byte[] data)
        {
            try
            {
                int offset = ExtractNameFromData(data, out string sourcePlayerName);
                using (MemoryStream stream = new MemoryStream(data, offset, data.Length - offset))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    string sceneName = reader.ReadString(); string objectName = reader.ReadString();
                    float x = reader.ReadSingle(); float y = reader.ReadSingle(); bool flipX = reader.ReadBoolean();
                    if (stream.Position != stream.Length) return;
                    BreakableSyncManager.ApplyRemoteBreak(sourcePlayerName, sceneName, objectName, new Vector2(x, y), flipX);
                }
            }
            catch (Exception ex) { ModLog.Warn($"Ignored malformed breakable packet: {ex.GetType().Name}: {ex.Message}"); }
        }

        // Shared Prie Dieu enemy respawn

        public void SendWorldReset()
        {
            if (!IsConnected || Core.LevelManager.currentLevel == null) return;

            string sceneName = Core.LevelManager.currentLevel.LevelName;
            if (string.IsNullOrEmpty(sceneName)) return;

            QueueMesssage(Encoding.UTF8.GetBytes(sceneName), NetworkType.WorldReset);
        }

        private void ReceiveWorldReset(byte[] data)
        {
            if (data == null || data.Length == 0) return;

            string sceneName = Encoding.UTF8.GetString(data);
            if (Core.LevelManager.currentLevel == null || Core.LevelManager.currentLevel.LevelName != sceneName)
                return;

            WorldResetManager.ApplyRemoteReset(sceneName);
        }

        // Shared enemy health and death

        public void SendEnemyDamageReport(string sceneName, string spawnPointId, int generation, long epoch, long observedRevision, string hitId, float resolvedDamage, string impactAudioId, byte damageType, byte orientation)
        {
            if (!IsConnected || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(spawnPointId) || generation < 0 || epoch < 0 ||
                observedRevision < 0 || string.IsNullOrEmpty(hitId) || resolvedDamage <= 0f || float.IsNaN(resolvedDamage) || float.IsInfinity(resolvedDamage) || damageType > 5 || orientation > 1) return;
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(sceneName); writer.Write(spawnPointId); writer.Write(generation); writer.Write(epoch); writer.Write(observedRevision);
                writer.Write(hitId); writer.Write(resolvedDamage); writer.Write(impactAudioId ?? string.Empty); writer.Write(damageType); writer.Write(orientation);
                QueueMesssage(stream.ToArray(), NetworkType.EnemyDamageReport);
            }
        }

        private void ReceiveEnemyDamageReport(byte[] data)
        {
            try
            {
                int offset = ExtractNameFromData(data, out string sourcePlayerName);
                using (MemoryStream stream = new MemoryStream(data, offset, data.Length - offset))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    string sceneName = reader.ReadString(); string spawnPointId = reader.ReadString();
                    int generation = reader.ReadInt32(); long epoch = reader.ReadInt64(); long observedRevision = reader.ReadInt64();
                    string hitId = reader.ReadString(); float resolvedDamage = reader.ReadSingle(); string impactAudioId = reader.ReadString(); byte damageType = reader.ReadByte(); byte orientation = reader.ReadByte();
                    if (stream.Position != stream.Length) return;
                    EnemyDeathSyncManager.ApplyAuthoritativeDamageReport(sourcePlayerName, sceneName, spawnPointId,
                        generation, epoch, observedRevision, hitId, resolvedDamage, impactAudioId, damageType, orientation);
                }
            }
            catch (Exception ex) { ModLog.Warn($"Ignored malformed enemy damage report: {ex.GetType().Name}: {ex.Message}"); }
        }

        public void SendEnemyHit(string sceneName, string spawnPointId, int generation, long epoch, long revision, string hitSourcePlayerName, byte damageType, byte orientation)
        {
            if (!IsConnected || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(spawnPointId) || generation < 0 || epoch < 0 || revision < 0 || string.IsNullOrEmpty(hitSourcePlayerName) || damageType > 5 || orientation > 1) return;
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(sceneName); writer.Write(spawnPointId); writer.Write(generation); writer.Write(epoch); writer.Write(revision); writer.Write(hitSourcePlayerName); writer.Write(damageType); writer.Write(orientation);
                QueueMesssage(stream.ToArray(), NetworkType.EnemyHit);
            }
        }

        private void ReceiveEnemyHit(byte[] data)
        {
            try
            {
                int offset = ExtractNameFromData(data, out string sourcePlayerName);
                using (MemoryStream stream = new MemoryStream(data, offset, data.Length - offset))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    string sceneName = reader.ReadString(); string spawnPointId = reader.ReadString();
                    int generation = reader.ReadInt32(); long epoch = reader.ReadInt64(); long revision = reader.ReadInt64(); string hitSourcePlayerName = reader.ReadString(); byte damageType = reader.ReadByte(); byte orientation = reader.ReadByte();
                    if (stream.Position != stream.Length || generation < 0 || epoch < 0 || revision < 0 || damageType > 5 || orientation > 1) return;
                    EnemyDeathSyncManager.ApplyRemoteHit(sourcePlayerName, hitSourcePlayerName, sceneName, spawnPointId, generation, epoch, revision, damageType, orientation);
                }
            }
            catch (Exception ex) { ModLog.Warn($"Ignored malformed enemy hit packet: {ex.GetType().Name}: {ex.Message}"); }
        }

        public void SendEnemyPosition(string sceneName, string spawnPointId, int generation, long epoch, long revision, Vector3 position, byte orientation, byte state, byte specialState, bool walking, float currentHealth)
        {
            if (!IsConnected || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(spawnPointId) || generation < 0 || epoch < 0 || revision < 0 || orientation > 1 || state > 4 ||
                float.IsNaN(position.x) || float.IsInfinity(position.x) || float.IsNaN(position.y) || float.IsInfinity(position.y) ||
                float.IsNaN(position.z) || float.IsInfinity(position.z) || currentHealth <= 0f ||
                float.IsNaN(currentHealth) || float.IsInfinity(currentHealth)) return;
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(sceneName); writer.Write(spawnPointId); writer.Write(generation); writer.Write(epoch); writer.Write(revision);
                writer.Write(position.x); writer.Write(position.y); writer.Write(position.z);
                writer.Write(orientation); writer.Write(state); writer.Write(specialState); writer.Write(walking); writer.Write(currentHealth);
                QueueMesssage(stream.ToArray(), NetworkType.EnemyPosition);
            }
        }

        private void ReceiveEnemyPosition(byte[] data)
        {
            try
            {
                using (MemoryStream stream = new MemoryStream(data))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    string sceneName = reader.ReadString(); string spawnPointId = reader.ReadString();
                    int generation = reader.ReadInt32();
                    long epoch = reader.ReadInt64(); long revision = reader.ReadInt64();
                    Vector3 position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    byte orientation = reader.ReadByte(); byte state = reader.ReadByte(); byte specialState = reader.ReadByte(); bool walking = reader.ReadBoolean();
                    float currentHealth = reader.ReadSingle();
                    if (stream.Position != stream.Length || generation < 0 || epoch < 0 || revision < 0 || orientation > 1 || state > 4 || currentHealth <= 0f ||
                        float.IsNaN(currentHealth) || float.IsInfinity(currentHealth) ||
                        float.IsNaN(position.x) || float.IsInfinity(position.x) || float.IsNaN(position.y) || float.IsInfinity(position.y) ||
                        float.IsNaN(position.z) || float.IsInfinity(position.z)) return;
                    EnemyDeathSyncManager.ApplyRemotePosition(sceneName, spawnPointId, generation, epoch, revision, position, orientation, state, specialState, walking, currentHealth);
                }
            }
            catch (Exception ex) { ModLog.Warn($"Ignored malformed enemy position packet: {ex.GetType().Name}: {ex.Message}"); }
        }

        public void SendEnemyStateReport(string sceneName, string spawnPointId, int generation, long epoch, long observedRevision, byte state, byte orientation)
        {
            if (!IsConnected || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(spawnPointId) ||
                generation < 0 || epoch < 0 || observedRevision < 0 || state > 2 || orientation > 1) return;
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(sceneName); writer.Write(spawnPointId); writer.Write(generation); writer.Write(epoch); writer.Write(observedRevision);
                writer.Write(state); writer.Write(orientation);
                QueueMesssage(stream.ToArray(), NetworkType.EnemyStateReport);
            }
        }

        private void ReceiveEnemyStateReport(byte[] data)
        {
            try
            {
                int offset = ExtractNameFromData(data, out string sourcePlayerName);
                using (MemoryStream stream = new MemoryStream(data, offset, data.Length - offset))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    string sceneName = reader.ReadString(); string spawnPointId = reader.ReadString();
                    int generation = reader.ReadInt32(); long epoch = reader.ReadInt64(); long observedRevision = reader.ReadInt64();
                    byte state = reader.ReadByte(); byte orientation = reader.ReadByte();
                    if (stream.Position != stream.Length || generation < 0 || epoch < 0 || observedRevision < 0 || state > 2 || orientation > 1 ||
                        string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(spawnPointId) || string.IsNullOrEmpty(sourcePlayerName)) return;
                    EnemyDeathSyncManager.ApplyRemoteCombatStateReport(sourcePlayerName, sceneName, spawnPointId,
                        generation, epoch, observedRevision, state, orientation);
                }
            }
            catch (Exception ex) { ModLog.Warn($"Ignored malformed enemy combat-state report: {ex.GetType().Name}: {ex.Message}"); }
        }

        // Debug enemy spawning (server assigns the shared ID; see DebugEnemySpawner)

        public void SendEnemyDebugSpawnRequest(string sceneName, string target, Vector3 position)
        {
            if (!IsConnected || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(target)) return;
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write((byte)0); writer.Write(sceneName); writer.Write(target);
                writer.Write(position.x); writer.Write(position.y);
                QueueMesssage(stream.ToArray(), NetworkType.EnemyDebugSpawn);
            }
        }

        public void SendEnemyDebugClearRequest(string sceneName)
        {
            if (!IsConnected || string.IsNullOrEmpty(sceneName)) return;
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write((byte)1); writer.Write(sceneName);
                QueueMesssage(stream.ToArray(), NetworkType.EnemyDebugSpawn);
            }
        }

        private void ReceiveEnemyDebugSpawn(byte[] data)
        {
            try
            {
                int offset = ExtractNameFromData(data, out string requesterName);
                using (MemoryStream stream = new MemoryStream(data, offset, data.Length - offset))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    byte op = reader.ReadByte();
                    string sceneName = reader.ReadString();
                    if (op == 0)
                    {
                        string id = reader.ReadString(); string target = reader.ReadString();
                        float x = reader.ReadSingle(); float y = reader.ReadSingle();
                        if (stream.Position != stream.Length) return;
                        DebugEnemySpawner.ApplyNetworkSpawn(requesterName, sceneName, id, target, new Vector3(x, y, 0f));
                    }
                    else if (op == 1)
                    {
                        if (stream.Position != stream.Length) return;
                        DebugEnemySpawner.ApplyNetworkClear(requesterName, sceneName);
                    }
                }
            }
            catch (Exception ex) { ModLog.Warn($"Ignored malformed debug enemy spawn packet: {ex.GetType().Name}: {ex.Message}"); }
        }

        public void SendEnemyExecutionStarted(string sceneName, string spawnPointId, int generation, long epoch, byte side)
        {
            if (!IsConnected || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(spawnPointId) ||
                generation < 0 || epoch < 0 || side > 2) return;
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(sceneName); writer.Write(spawnPointId);
                writer.Write(generation); writer.Write(epoch); writer.Write(side);
                QueueMesssage(stream.ToArray(), NetworkType.EnemyExecutionStarted);
            }
        }

        private void ReceiveEnemyExecutionStarted(byte[] data)
        {
            try
            {
                int offset = ExtractNameFromData(data, out string sourcePlayerName);
                using (MemoryStream stream = new MemoryStream(data, offset, data.Length - offset))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    string sceneName = reader.ReadString(); string spawnPointId = reader.ReadString();
                    int generation = reader.ReadInt32(); long epoch = reader.ReadInt64(); byte side = reader.ReadByte();
                    if (stream.Position != stream.Length || generation < 0 || epoch < 0 || side > 2 ||
                        string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(spawnPointId) || string.IsNullOrEmpty(sourcePlayerName)) return;
                    EnemyDeathSyncManager.ApplyRemoteExecutionStarted(sourcePlayerName, sceneName, spawnPointId, generation, epoch, side);
                }
            }
            catch (Exception ex) { ModLog.Warn($"Ignored malformed WheelCarrier execution packet: {ex.GetType().Name}: {ex.Message}"); }
        }

        // Sent by the server right after the intro, before anything about enemies.
        private void ReceiveEnemyDeathCounts(byte[] data)
        {
            using (MemoryStream stream = new MemoryStream(data))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                int count = reader.ReadInt32();
                for (int i = 0; i < count; i++)
                    EnemyDeathSyncManager.ReceiveDeathCount(reader.ReadString(), reader.ReadString(), reader.ReadInt32());
            }
            EnemySyncManager.RefreshIdentities();
        }

        internal void SendEnemyRoster(string targetPlayerName, string sceneName, long epoch, List<EnemyRosterSync.Entry> entries)
        {
            if (!IsConnected) return;
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(targetPlayerName); writer.Write(sceneName); writer.Write(epoch); writer.Write(entries.Count);
                foreach (EnemyRosterSync.Entry entry in entries)
                {
                    writer.Write(entry.SpawnPointId); writer.Write(entry.Generation); writer.Write(entry.Alive);
                }
                QueueMesssage(stream.ToArray(), NetworkType.EnemyRoster);
            }
        }

        private void ReceiveEnemyRoster(byte[] data)
        {
            int offset = ExtractNameFromData(data, out string sourcePlayerName);
            string sceneName; long epoch;
            List<EnemyRosterSync.Entry> entries = new List<EnemyRosterSync.Entry>();
            using (MemoryStream stream = new MemoryStream(data, offset, data.Length - offset))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                reader.ReadString(); sceneName = reader.ReadString(); epoch = reader.ReadInt64();
                int count = reader.ReadInt32();
                for (int i = 0; i < count; i++)
                    entries.Add(new EnemyRosterSync.Entry(reader.ReadString(), reader.ReadInt32(), reader.ReadBoolean()));
            }
            EnemyRosterSync.Apply(sourcePlayerName, sceneName, epoch, entries);
        }

        public void SendEnemyHeadSpawn(string sceneName, string throwerId, int generation, long epoch, string headId, Vector2 position)
        {
            if (!IsConnected || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(throwerId) ||
                string.IsNullOrEmpty(headId) || generation < 0 || epoch < 0) return;
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(sceneName); writer.Write(throwerId); writer.Write(generation); writer.Write(epoch);
                writer.Write(headId); writer.Write(position.x); writer.Write(position.y);
                QueueMesssage(stream.ToArray(), NetworkType.EnemyHeadSpawn);
            }
        }

        private void ReceiveEnemyHeadSpawn(byte[] data)
        {
            try
            {
                int offset = ExtractNameFromData(data, out string sourcePlayerName);
                using (MemoryStream stream = new MemoryStream(data, offset, data.Length - offset))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    string sceneName = reader.ReadString(); string throwerId = reader.ReadString();
                    int generation = reader.ReadInt32(); long epoch = reader.ReadInt64();
                    string headId = reader.ReadString();
                    float x = reader.ReadSingle(); float y = reader.ReadSingle();
                    if (stream.Position != stream.Length) return;
                    ChasingHeadSpawnSync.ApplyRemoteSpawn(sourcePlayerName, sceneName, throwerId, generation, epoch, headId, new Vector2(x, y));
                }
            }
            catch (Exception ex) { ModLog.Warn($"Ignored malformed head spawn packet: {ex.GetType().Name}: {ex.Message}"); }
        }

        public void SendEnemyPropEvent(string sceneName, string ownerId, int generation, long epoch, byte op, int index, Vector2 position)
        {
            if (!IsConnected || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(ownerId) ||
                generation < 0 || epoch < 0 || op > ProgressSync.EnemySyncHandler.PropGuarded || index <= 0) return;
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(sceneName); writer.Write(ownerId); writer.Write(generation); writer.Write(epoch);
                writer.Write(op); writer.Write(index); writer.Write(position.x); writer.Write(position.y);
                QueueMesssage(stream.ToArray(), NetworkType.EnemyPropEvent);
            }
        }

        private void ReceiveEnemyPropEvent(byte[] data)
        {
            try
            {
                int offset = ExtractNameFromData(data, out string sourcePlayerName);
                using (MemoryStream stream = new MemoryStream(data, offset, data.Length - offset))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    string sceneName = reader.ReadString(); string ownerId = reader.ReadString();
                    int generation = reader.ReadInt32(); long epoch = reader.ReadInt64();
                    byte op = reader.ReadByte(); int index = reader.ReadInt32();
                    float x = reader.ReadSingle(); float y = reader.ReadSingle();
                    if (stream.Position != stream.Length || op > ProgressSync.EnemySyncHandler.PropGuarded || index <= 0) return;
                    EnemyPropSync.ApplyRemote(sourcePlayerName, sceneName, ownerId, generation, op, index, new Vector2(x, y));
                }
            }
            catch (Exception ex) { ModLog.Warn($"Ignored malformed enemy prop packet: {ex.GetType().Name}: {ex.Message}"); }
        }

        public void SendEnemyAttack(string sceneName, string spawnPointId, int generation, long epoch, long revision, byte orientation)
        {
            if (!IsConnected || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(spawnPointId) ||
                generation < 0 || epoch < 0 || revision < 0 || orientation > 1) return;

            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(sceneName);
                writer.Write(spawnPointId);
                writer.Write(generation);
                writer.Write(epoch); writer.Write(revision);
                writer.Write(orientation);
                QueueMesssage(stream.ToArray(), NetworkType.EnemyAttack);
            }
        }

        private void ReceiveEnemyAttack(byte[] data)
        {
            try
            {
                if (data == null || data.Length < 2) return;
                int nameLength = data[0];
                if (nameLength == 0 || data.Length <= nameLength + 1) return;
                string sourcePlayerName = Encoding.UTF8.GetString(data, 1, nameLength);
                using (MemoryStream stream = new MemoryStream(data, nameLength + 1, data.Length - nameLength - 1))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    string sceneName = reader.ReadString();
                    string spawnPointId = reader.ReadString();
                    int generation = reader.ReadInt32();
                    long epoch = reader.ReadInt64(); long revision = reader.ReadInt64();
                    byte orientation = reader.ReadByte();
                    if (stream.Position != stream.Length || generation < 0 || epoch < 0 || revision < 0 || orientation > 1 || string.IsNullOrEmpty(sceneName) ||
                        string.IsNullOrEmpty(spawnPointId))
                    {
                        SharedDiagnosticLogger.Warn($"[EnemyAttackSyncDiag] Network packet rejected as malformed after sender parse source={sourcePlayerName}, payloadLength={data.Length}");
                        return;
                    }

                    SharedDiagnosticLogger.Info($"[EnemyAttackSyncDiag] Network packet received source={sourcePlayerName}, scene={sceneName}, spawn={spawnPointId}, generation={generation}, epoch={epoch}, orientation={orientation}, localPlayer={Main.Multiplayer?.PlayerName}");
                    EnemyDeathSyncManager.ApplyRemoteAttack(sceneName, spawnPointId, generation, epoch, revision, orientation, sourcePlayerName);
                }
            }
            catch (Exception ex)
            {
                ModLog.Warn($"Ignored malformed enemy attack packet: {ex.GetType().Name}: {ex.Message}");
            }
        }

        public void SendEnemyDeath(string sceneName, string spawnPointId, int generation, long epoch, long revision)
        {
            if (!IsConnected || string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(spawnPointId) || generation < 0 || epoch < 0 || revision < 0) return;

            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(sceneName);
                writer.Write(spawnPointId);
                writer.Write(generation);
                writer.Write(epoch); writer.Write(revision);
                QueueMesssage(stream.ToArray(), NetworkType.EnemyDeath);
            }
        }

        private void ReceiveEnemyDeath(byte[] data)
        {
            try
            {
                using (MemoryStream stream = new MemoryStream(data))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    string sceneName = reader.ReadString();
                    string spawnPointId = reader.ReadString();
                    int generation = reader.ReadInt32();
                    long epoch = reader.ReadInt64(); long revision = reader.ReadInt64();
                    if (stream.Position != stream.Length || generation < 0 || epoch < 0 || revision < 0) return;

                    EnemyDeathSyncManager.ApplyRemoteDeath(sceneName, spawnPointId, generation, epoch, revision);
                }
            }
            catch (Exception ex)
            {
                ModLog.Warn($"Ignored malformed enemy death packet: {ex.GetType().Name}: {ex.Message}");
            }
        }

        // Effect

        public void SendEffect(EffectType effectType)
        {
            QueueMesssage(new byte[] { (byte)effectType }, NetworkType.Effect);
        }

        private void ReceiveEffect(byte[] data)
        {
            int startIdx = ExtractNameFromData(data, out string playerName);
            EffectType effectType = (EffectType)data[startIdx];

            Main.Multiplayer.AttackManager.ReceiveEffect(playerName, effectType);
        }

        // Player impact effects

        public void SendPlayerImpact(Vector3 position, byte effectKind, byte bloodType, bool facingRight)
        {
            List<byte> bytes = new();
            bytes.AddRange(BitConverter.GetBytes(position.x));
            bytes.AddRange(BitConverter.GetBytes(position.y));
            bytes.AddRange(BitConverter.GetBytes(position.z));
            bytes.Add(effectKind);
            bytes.Add(bloodType);
            bytes.Add((byte)(facingRight ? 1 : 0));
            QueueMesssage(bytes.ToArray(), NetworkType.PlayerImpact);
        }

        private void ReceivePlayerImpact(byte[] data)
        {
            int startIdx = ExtractNameFromData(data, out string playerName);
            if (data.Length - startIdx != 15)
                return;

            Vector3 position = new(
                BitConverter.ToSingle(data, startIdx),
                BitConverter.ToSingle(data, startIdx + 4),
                BitConverter.ToSingle(data, startIdx + 8));
            byte effectKind = data[startIdx + 12];
            byte bloodType = data[startIdx + 13];
            bool facingRight = data[startIdx + 14] != 0;

            Main.Multiplayer.AttackManager.ReceivePlayerImpact(playerName, position, effectKind, bloodType, facingRight);
        }

        // Ping

        public void SendPing(float time, ushort ping)
        {
            var bytes = new List<byte>();
            bytes.AddRange(BitConverter.GetBytes(time));
            bytes.AddRange(BitConverter.GetBytes(ping));

            QueueMesssage(bytes.ToArray(), NetworkType.Ping);
        }

        private void ReceivePing(byte[] data)
        {
            float time = BitConverter.ToSingle(data, 0);

            int idx = 4;
            while (idx < data.Length)
            {
                byte length = data[idx];
                string name = Encoding.UTF8.GetString(data, idx + 1, length);
                ushort ping = BitConverter.ToUInt16(data, idx + 1 + length);
                idx += 1 + length + 2;

                Main.Multiplayer.OtherPlayerManager.ReceivePing(name, ping);
            }

            Main.Multiplayer.PingManager.ReceivePing(time);
        }

        // Co-op death

        public void SendPlayerLife(LifeOp op, byte[] payload)
        {
            if (!IsConnected) return;
            byte[] data = new byte[payload.Length + 1];
            data[0] = (byte)op;
            payload.CopyTo(data, 1);
            QueueMesssage(data, NetworkType.PlayerLife);
        }

        private void ReceivePlayerLife(byte[] data)
        {
            int startIdx = ExtractNameFromData(data, out string playerName);
            if (data.Length <= startIdx) return;
            Main.Multiplayer.CoopDeathManager.Receive(playerName, (LifeOp)data[startIdx], data, startIdx + 1);
        }

        // Maybe replace name with entire ConnectInfo
        public delegate void ConnectDelegate(bool success, RefusalType refusal);
        public event ConnectDelegate OnConnect;

    }
}
