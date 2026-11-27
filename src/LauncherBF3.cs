using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Management;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace LauncherBF3
{
    internal static class NativeWin32
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void TryEnableDarkTitleBar(IntPtr handle)
        {
            try
            {
                int darkMode = 1;
                if (DwmSetWindowAttribute(handle, 20, ref darkMode, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(handle, 19, ref darkMode, sizeof(int));
                }
            }
            catch
            {
            }
        }
    }

    internal static class NativeSqlite
    {
        private const int SqliteOk = 0;
        private const int SqliteOpenReadWrite = 0x00000002;

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_open_v2(byte[] filename, out IntPtr ppDb, int flags, IntPtr zVfs);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_busy_timeout(IntPtr db, int ms);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr arg, out IntPtr errMsg);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.StdCall)]
        private static extern void sqlite3_free(IntPtr ptr);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_close(IntPtr db);

        private static byte[] ToUtf8Z(string text)
        {
            byte[] raw = Encoding.UTF8.GetBytes(text);
            byte[] res = new byte[raw.Length + 1];
            Buffer.BlockCopy(raw, 0, res, 0, raw.Length);
            res[raw.Length] = 0;
            return res;
        }

        public static bool ClearFunBotsSettingsCache(string dbPath, out string errorDetail)
        {
            errorDetail = null;
            if (!File.Exists(dbPath))
            {
                return true;
            }

            IntPtr db = IntPtr.Zero;
            try
            {
                int openRc = sqlite3_open_v2(ToUtf8Z(dbPath), out db, SqliteOpenReadWrite, IntPtr.Zero);
                if (openRc != SqliteOk || db == IntPtr.Zero)
                {
                    errorDetail = "mod.db en uso por el servidor";
                    return false;
                }

                sqlite3_busy_timeout(db, 1500);

                string[] statements = new string[]
                {
                    "DELETE FROM FB_Settings;",
                    "DELETE FROM FB_Config_Trace;"
                };

                for (int i = 0; i < statements.Length; i++)
                {
                    IntPtr errPtr = IntPtr.Zero;
                    int execRc = sqlite3_exec(db, ToUtf8Z(statements[i]), IntPtr.Zero, IntPtr.Zero, out errPtr);
                    if (execRc != SqliteOk)
                    {
                        string msg = errPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(errPtr) : "";
                        if (errPtr != IntPtr.Zero)
                        {
                            sqlite3_free(errPtr);
                        }

                        if (msg == null || msg.IndexOf("no such table", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            errorDetail = string.IsNullOrEmpty(msg) ? "Error SQLite (" + execRc + ")" : msg;
                            return false;
                        }
                    }
                    else if (errPtr != IntPtr.Zero)
                    {
                        sqlite3_free(errPtr);
                    }
                }

                return true;
            }
            catch (DllNotFoundException)
            {
                errorDetail = "winsqlite3.dll no disponible en esta versi\u00f3n de Windows";
                return false;
            }
            catch (Exception ex)
            {
                errorDetail = ex.Message;
                return false;
            }
            finally
            {
                if (db != IntPtr.Zero)
                {
                    try
                    {
                        sqlite3_close(db);
                    }
                    catch
                    {
                    }
                }
            }
        }
    }

    internal class VuServerStatus
    {
        public bool Online;
        public int ReadyState; // 0 = offline, 1 = conectado/cargando, 2 = AcceptingPlayers
        public string ServerName;
        public int Players;
        public int MaxPlayers;
        public string ModeCode;
        public string MapCode;
        public string Team1Tickets;
        public string Team2Tickets;
        public string StateLabel;
        public string RawSummary;

        public VuServerStatus()
        {
            ServerName = "-";
            ModeCode = "-";
            MapCode = "-";
            Team1Tickets = "-";
            Team2Tickets = "-";
            StateLabel = "DETENIDO";
            RawSummary = "";
        }
    }

    internal static class VuRconClient
    {
        public static VuServerStatus QueryServerInfo(int port)
        {
            VuServerStatus status = new VuServerStatus();
            string[] words = SendSingleCommand(port, null, new string[] { "serverInfo" });
            if (words == null || words.Length == 0)
            {
                return status;
            }

            status.Online = true;
            status.ReadyState = 1;
            status.RawSummary = string.Join(" | ", words);

            if (!string.Equals(words[0], "OK", StringComparison.OrdinalIgnoreCase))
            {
                status.StateLabel = words[0];
                return status;
            }

            if (words.Length > 1) status.ServerName = words[1];
            int parsedInt;
            if (words.Length > 2 && int.TryParse(words[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedInt)) status.Players = parsedInt;
            if (words.Length > 3 && int.TryParse(words[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedInt)) status.MaxPlayers = parsedInt;
            if (words.Length > 4) status.ModeCode = words[4];
            if (words.Length > 5) status.MapCode = words[5];

            // Detectar estado y tickets (despues de round/totalRounds suele venir numTeams + tickets)
            for (int i = 0; i < words.Length; i++)
            {
                if (string.Equals(words[i], "AcceptingPlayers", StringComparison.OrdinalIgnoreCase))
                {
                    status.ReadyState = 2;
                    status.StateLabel = "EN L\u00cdNEA (AcceptingPlayers)";
                }
                else if (string.Equals(words[i], "ConnectedToBackend", StringComparison.OrdinalIgnoreCase) && status.ReadyState < 2)
                {
                    status.StateLabel = "ZEUS OK (Cargando mapa)";
                }
            }

            if (words.Length > 10)
            {
                int teamCount;
                if (int.TryParse(words[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out teamCount) && teamCount >= 2 && words.Length > 10)
                {
                    status.Team1Tickets = words[9];
                    status.Team2Tickets = words[10];
                }
            }

            if (string.Equals(status.StateLabel, "DETENIDO", StringComparison.Ordinal))
            {
                status.StateLabel = "CONECTADO";
            }

            return status;
        }

        public static int QueryServerState(int port)
        {
            VuServerStatus st = QueryServerInfo(port);
            return st.ReadyState;
        }

        public static string[] SendSingleCommand(int port, string password, string[] commandWords)
        {
            List<string[]> batch = new List<string[]>();
            batch.Add(commandWords);
            List<string[]> results = SendCommandBatch(port, password, batch);
            if (results == null || results.Count == 0)
            {
                return null;
            }
            return results[results.Count - 1];
        }

        public static List<string[]> SendCommandBatch(int port, string password, List<string[]> commands)
        {
            List<string[]> results = new List<string[]>();
            TcpClient client = null;
            try
            {
                client = new TcpClient();
                IAsyncResult ar = client.BeginConnect("127.0.0.1", port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(700, false) || !client.Connected)
                {
                    return null;
                }
                client.EndConnect(ar);

                NetworkStream stream = client.GetStream();
                stream.ReadTimeout = 1200;
                stream.WriteTimeout = 1200;

                uint seq = 1;
                if (!string.IsNullOrEmpty(password))
                {
                    string[] loginResp = ExchangePacket(stream, seq++, new string[] { "login.plainText", password });
                    if (loginResp == null)
                    {
                        return null;
                    }
                    if (loginResp.Length == 0 || !string.Equals(loginResp[0], "OK", StringComparison.OrdinalIgnoreCase))
                    {
                        results.Add(new string[] { "AUTH_ERROR", loginResp.Length > 0 ? string.Join(" ", loginResp) : "Sin respuesta" });
                        return results;
                    }
                }

                for (int i = 0; i < commands.Count; i++)
                {
                    string[] resp = ExchangePacket(stream, seq++, commands[i]);
                    if (resp == null)
                    {
                        results.Add(new string[] { "ERR", "Sin respuesta del servidor" });
                    }
                    else
                    {
                        results.Add(resp);
                    }
                }

                return results;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (client != null)
                {
                    try
                    {
                        client.Close();
                    }
                    catch
                    {
                    }
                }
            }
        }

        public static string[] ParseCommandLineWords(string input)
        {
            List<string> words = new List<string>();
            if (string.IsNullOrEmpty(input)) return words.ToArray();

            StringBuilder cur = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < input.Length; i++)
            {
                char ch = input[i];
                if (ch == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (char.IsWhiteSpace(ch) && !inQuotes)
                {
                    if (cur.Length > 0)
                    {
                        words.Add(cur.ToString());
                        cur.Length = 0;
                    }
                }
                else
                {
                    cur.Append(ch);
                }
            }

            if (cur.Length > 0)
            {
                words.Add(cur.ToString());
            }

            return words.ToArray();
        }

        private static string[] ExchangePacket(NetworkStream stream, uint seq, string[] words)
        {
            int bodySize = 0;
            byte[][] encoded = new byte[words.Length][];
            for (int i = 0; i < words.Length; i++)
            {
                encoded[i] = Encoding.UTF8.GetBytes(words[i] ?? "");
                bodySize += 4 + encoded[i].Length + 1;
            }

            int totalSize = 12 + bodySize;
            byte[] pkt = new byte[totalSize];
            WriteUInt32LE(pkt, 0, seq & 0x3FFFFFFFu);
            WriteUInt32LE(pkt, 4, (uint)totalSize);
            WriteUInt32LE(pkt, 8, (uint)words.Length);

            int pos = 12;
            for (int i = 0; i < encoded.Length; i++)
            {
                WriteUInt32LE(pkt, pos, (uint)encoded[i].Length);
                pos += 4;
                Buffer.BlockCopy(encoded[i], 0, pkt, pos, encoded[i].Length);
                pos += encoded[i].Length;
                pkt[pos++] = 0;
            }

            stream.Write(pkt, 0, pkt.Length);

            byte[] header = new byte[12];
            if (!ReadExact(stream, header, 12)) return null;

            uint respSize = BitConverter.ToUInt32(header, 4);
            uint numWords = BitConverter.ToUInt32(header, 8);
            if (respSize < 12 || respSize > 131072) return null;

            int respBodyLen = (int)(respSize - 12);
            byte[] body = new byte[respBodyLen];
            if (!ReadExact(stream, body, respBodyLen)) return null;

            List<string> outWords = new List<string>();
            int rpos = 0;
            for (uint i = 0; i < numWords && rpos + 4 <= respBodyLen; i++)
            {
                int wlen = (int)BitConverter.ToUInt32(body, rpos);
                rpos += 4;
                if (wlen < 0 || rpos + wlen > respBodyLen) break;
                outWords.Add(Encoding.UTF8.GetString(body, rpos, wlen));
                rpos += wlen + 1;
            }

            return outWords.ToArray();
        }

        private static void WriteUInt32LE(byte[] buf, int offset, uint val)
        {
            buf[offset] = (byte)(val & 0xFF);
            buf[offset + 1] = (byte)((val >> 8) & 0xFF);
            buf[offset + 2] = (byte)((val >> 16) & 0xFF);
            buf[offset + 3] = (byte)((val >> 24) & 0xFF);
        }

        private static bool ReadExact(NetworkStream stream, byte[] buffer, int count)
        {
            int offset = 0;
            while (offset < count)
            {
                int read = stream.Read(buffer, offset, count - offset);
                if (read <= 0) return false;
                offset += read;
            }
            return true;
        }
    }

    internal static class EmbeddedUserTweaksMod
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        private const string ModJsonContent =
            "{\r\n" +
            "\t\"Name\": \"user-tweaks\",\r\n" +
            "\t\"Authors\": [\"BF3 VU Studio\"],\r\n" +
            "\t\"Description\": \"Player-only weapon damage (bolt-action snipers 1-shot kill) and centered static universal vehicle zoom.\",\r\n" +
            "\t\"Version\": \"2.0.0\",\r\n" +
            "\t\"HasWebUI\": false,\r\n" +
            "\t\"HasVeniceEXT\": true\r\n" +
            "}\r\n";

        private const string SharedInitLua =
            "require('__shared/Config')\r\n" +
            "\r\n" +
            "-- Zoom optico nativo, CENTRADO en la mira, estatico (1 click / toggle), sin animacion ni sacudidas.\r\n" +
            "local ALTERNATE_VIEW_ENABLED_FIELD_ID = 541013693\r\n" +
            "local m_HeliKeywords = { 'ah6', 'z11w', 'z-11w', 'ah1z', 'mi28', 'uh1', 'venom', 'ka60', 'kasatka' }\r\n" +
            "\r\n" +
            "local function _IsHeliPartition(p_LowerName)\r\n" +
            "\tfor i = 1, #m_HeliKeywords do\r\n" +
            "\t\tif p_LowerName:find(m_HeliKeywords[i], 1, true) ~= nil then\r\n" +
            "\t\t\treturn true\r\n" +
            "\t\tend\r\n" +
            "\tend\r\n" +
            "\treturn false\r\n" +
            "end\r\n" +
            "\r\n" +
            "local function _ClampZoomFactor(p_Val)\r\n" +
            "\tlocal s_Zoom = tonumber(p_Val) or 2.5\r\n" +
            "\tif s_Zoom < 1.2 then s_Zoom = 1.2 end\r\n" +
            "\tif s_Zoom > 6.0 then s_Zoom = 6.0 end\r\n" +
            "\treturn s_Zoom\r\n" +
            "end\r\n" +
            "\r\n" +
            "Events:Subscribe('Partition:Loaded', function(p_Partition)\r\n" +
            "\tif not UserTweaksConfig.EnableVehicleZoom or p_Partition == nil then\r\n" +
            "\t\treturn\r\n" +
            "\tend\r\n" +
            "\r\n" +
            "\tlocal s_PartName = p_Partition.name\r\n" +
            "\tif type(s_PartName) ~= 'string' then\r\n" +
            "\t\treturn\r\n" +
            "\tend\r\n" +
            "\r\n" +
            "\tlocal s_LowerName = s_PartName:lower()\r\n" +
            "\tif s_LowerName:find('vehicles/', 1, true) == nil then\r\n" +
            "\t\treturn\r\n" +
            "\tend\r\n" +
            "\tif s_LowerName:find('hellfire_tv', 1, true) ~= nil then\r\n" +
            "\t\treturn\r\n" +
            "\tend\r\n" +
            "\r\n" +
            "\tlocal s_ZoomFactor = _ClampZoomFactor(UserTweaksConfig.VehicleZoomFactor)\r\n" +
            "\tlocal s_IsHeli = _IsHeliPartition(s_LowerName)\r\n" +
            "\tlocal s_ZoomCamGuids = {}\r\n" +
            "\tlocal s_AddedAlts = {}\r\n" +
            "\r\n" +
            "\tfor _, l_Instance in pairs(p_Partition.instances) do\r\n" +
            "\t\tif l_Instance ~= nil then\r\n" +
            "\t\t\tif l_Instance:Is('CameraData') then\r\n" +
            "\t\t\t\tpcall(function()\r\n" +
            "\t\t\t\t\tlocal s_CamData = CameraData(l_Instance)\r\n" +
            "\t\t\t\t\ts_CamData:MakeWritable()\r\n" +
            "\t\t\t\t\ts_CamData.shakeFactor = 0.0\r\n" +
            "\t\t\t\tend)\r\n" +
            "\t\t\tend\r\n" +
            "\r\n" +
            "\t\t\tif l_Instance:Is('CameraComponentData') then\r\n" +
            "\t\t\t\tpcall(function()\r\n" +
            "\t\t\t\t\tlocal s_CamComp = CameraComponentData(l_Instance)\r\n" +
            "\t\t\t\t\ts_CamComp:MakeWritable()\r\n" +
            "\r\n" +
            "\t\t\t\t\tif s_CamComp.camera ~= nil then\r\n" +
            "\t\t\t\t\t\tpcall(function()\r\n" +
            "\t\t\t\t\t\t\tlocal s_InnerCam = CameraData(s_CamComp.camera)\r\n" +
            "\t\t\t\t\t\t\ts_InnerCam:MakeWritable()\r\n" +
            "\t\t\t\t\t\t\ts_InnerCam.shakeFactor = 0.0\r\n" +
            "\t\t\t\t\t\tend)\r\n" +
            "\t\t\t\t\tend\r\n" +
            "\r\n" +
            "\t\t\t\t\tif s_CamComp.regularView ~= nil then\r\n" +
            "\t\t\t\t\t\tpcall(function()\r\n" +
            "\t\t\t\t\t\t\tlocal s_Reg = RegularCameraViewData(s_CamComp.regularView)\r\n" +
            "\t\t\t\t\t\t\ts_Reg:MakeWritable()\r\n" +
            "\t\t\t\t\t\t\ts_Reg.allowFieldOfViewScaling = false\r\n" +
            "\t\t\t\t\t\tend)\r\n" +
            "\t\t\t\t\tend\r\n" +
            "\r\n" +
            "\t\t\t\t\tif not s_CamComp.isFirstPerson then\r\n" +
            "\t\t\t\t\t\treturn\r\n" +
            "\t\t\t\t\tend\r\n" +
            "\r\n" +
            "\t\t\t\t\tlocal s_BaseFov = 55.0\r\n" +
            "\t\t\t\t\tif s_CamComp.regularView ~= nil and s_CamComp.regularView.fieldOfView ~= nil and s_CamComp.regularView.fieldOfView >= 25.0 then\r\n" +
            "\t\t\t\t\t\ts_BaseFov = s_CamComp.regularView.fieldOfView\r\n" +
            "\t\t\t\t\tend\r\n" +
            "\t\t\t\t\tlocal s_TargetFov = math.max(10.0, math.min(40.0, s_BaseFov / s_ZoomFactor))\r\n" +
            "\r\n" +
            "\t\t\t\t\tlocal s_AltView = s_CamComp.alternateView\r\n" +
            "\t\t\t\t\tif s_AltView ~= nil then\r\n" +
            "\t\t\t\t\t\tlocal s_Alt = AlternateCameraViewData(s_AltView)\r\n" +
            "\t\t\t\t\t\ts_Alt:MakeWritable()\r\n" +
            "\r\n" +
            "\t\t\t\t\t\tlocal s_OldFov = s_Alt.fieldOfView or 55.0\r\n" +
            "\t\t\t\t\t\tlocal s_IsZoomOptic = (not s_Alt.flirEnabled) and (s_OldFov <= 35.0)\r\n" +
            "\t\t\t\t\t\tlocal s_IsHeliPilotAlt = s_IsHeli and (not s_Alt.flirEnabled) and (s_OldFov >= 45.0)\r\n" +
            "\r\n" +
            "\t\t\t\t\t\ts_Alt.worldSpaceLockEfficiency = 0.0\r\n" +
            "\t\t\t\t\t\ts_Alt.allowFieldOfViewScaling = false\r\n" +
            "\r\n" +
            "\t\t\t\t\t\tif s_IsZoomOptic or s_IsHeliPilotAlt then\r\n" +
            "\t\t\t\t\t\t\tif s_IsHeliPilotAlt then\r\n" +
            "\t\t\t\t\t\t\t\ts_Alt.mesh = nil\r\n" +
            "\t\t\t\t\t\t\t\ts_Alt.lockMeshToRenderView = false\r\n" +
            "\t\t\t\t\t\t\telseif s_Alt.mesh ~= nil and s_Alt.meshOffset ~= nil and s_Alt.meshOffset.z > 0.2 and s_OldFov > 5.0 then\r\n" +
            "\t\t\t\t\t\t\t\tlocal s_Scale = math.tan(math.rad(s_OldFov * 0.5)) / math.tan(math.rad(s_TargetFov * 0.5))\r\n" +
            "\t\t\t\t\t\t\t\ts_Alt.meshOffset = Vec3(s_Alt.meshOffset.x, s_Alt.meshOffset.y, s_Alt.meshOffset.z * s_Scale)\r\n" +
            "\t\t\t\t\t\t\tend\r\n" +
            "\r\n" +
            "\t\t\t\t\t\t\ts_Alt.fieldOfView = s_TargetFov\r\n" +
            "\t\t\t\t\t\t\ts_Alt.fovTransitionTime = 0.0\r\n" +
            "\t\t\t\t\t\t\ts_Alt.fadeInDuration = 0.0\r\n" +
            "\t\t\t\t\t\t\ts_Alt.fadeOutDuration = 0.0\r\n" +
            "\t\t\t\t\t\t\ts_Alt.blackDuration = 0.0\r\n" +
            "\t\t\t\t\t\t\ts_Alt.fadeToBlack = false\r\n" +
            "\t\t\t\t\t\t\ts_Alt.toggleViewChange = true\r\n" +
            "\t\t\t\t\t\t\ts_Alt.useProfileOptionForToggleViewChange = false\r\n" +
            "\r\n" +
            "\t\t\t\t\t\t\ts_CamComp.alternateViewEnabled = true\r\n" +
            "\t\t\t\t\t\t\tif l_Instance.instanceGuid ~= nil then\r\n" +
            "\t\t\t\t\t\t\t\ts_ZoomCamGuids[tostring(l_Instance.instanceGuid)] = true\r\n" +
            "\t\t\t\t\t\t\tend\r\n" +
            "\t\t\t\t\t\tend\r\n" +
            "\t\t\t\t\telse\r\n" +
            "\t\t\t\t\t\tlocal s_NewAlt = AlternateCameraViewData()\r\n" +
            "\t\t\t\t\t\ts_NewAlt.fieldOfView = s_TargetFov\r\n" +
            "\t\t\t\t\t\ts_NewAlt.worldSpaceLockEfficiency = 0.0\r\n" +
            "\t\t\t\t\t\ts_NewAlt.fovTransitionTime = 0.0\r\n" +
            "\t\t\t\t\t\ts_NewAlt.fadeInDuration = 0.0\r\n" +
            "\t\t\t\t\t\ts_NewAlt.fadeOutDuration = 0.0\r\n" +
            "\t\t\t\t\t\ts_NewAlt.blackDuration = 0.0\r\n" +
            "\t\t\t\t\t\ts_NewAlt.fadeToBlack = false\r\n" +
            "\t\t\t\t\t\ts_NewAlt.allowFieldOfViewScaling = false\r\n" +
            "\t\t\t\t\t\ts_NewAlt.lockMeshToRenderView = false\r\n" +
            "\t\t\t\t\t\ts_NewAlt.toggleViewChange = true\r\n" +
            "\t\t\t\t\t\ts_NewAlt.useProfileOptionForToggleViewChange = false\r\n" +
            "\t\t\t\t\t\ts_NewAlt.flirEnabled = false\r\n" +
            "\r\n" +
            "\t\t\t\t\t\ts_CamComp.alternateView = s_NewAlt\r\n" +
            "\t\t\t\t\t\ts_CamComp.alternateViewEnabled = true\r\n" +
            "\t\t\t\t\t\ts_AddedAlts[#s_AddedAlts + 1] = s_NewAlt\r\n" +
            "\t\t\t\t\tend\r\n" +
            "\t\t\t\tend)\r\n" +
            "\t\t\tend\r\n" +
            "\t\tend\r\n" +
            "\tend\r\n" +
            "\r\n" +
            "\tfor i = 1, #s_AddedAlts do\r\n" +
            "\t\tpcall(function()\r\n" +
            "\t\t\tp_Partition:AddInstance(s_AddedAlts[i])\r\n" +
            "\t\tend)\r\n" +
            "\tend\r\n" +
            "\r\n" +
            "\tfor _, l_Instance in pairs(p_Partition.instances) do\r\n" +
            "\t\tif l_Instance ~= nil and l_Instance:Is('VehicleBlueprint') then\r\n" +
            "\t\t\tpcall(function()\r\n" +
            "\t\t\t\tlocal s_Bp = VehicleBlueprint(l_Instance)\r\n" +
            "\t\t\t\tlocal s_Conns = s_Bp.propertyConnections\r\n" +
            "\t\t\t\tlocal s_NeedsEdit = false\r\n" +
            "\t\t\t\tfor i = 1, #s_Conns do\r\n" +
            "\t\t\t\t\tlocal l_Pc = s_Conns[i]\r\n" +
            "\t\t\t\t\tif l_Pc ~= nil and l_Pc.targetFieldId == ALTERNATE_VIEW_ENABLED_FIELD_ID and\r\n" +
            "\t\t\t\t\t\tl_Pc.source ~= nil and l_Pc.source:Is('UnlockComponentData') and\r\n" +
            "\t\t\t\t\t\tl_Pc.target ~= nil and l_Pc.target.instanceGuid ~= nil and\r\n" +
            "\t\t\t\t\t\ts_ZoomCamGuids[tostring(l_Pc.target.instanceGuid)] then\r\n" +
            "\t\t\t\t\t\ts_NeedsEdit = true\r\n" +
            "\t\t\t\t\t\tbreak\r\n" +
            "\t\t\t\t\tend\r\n" +
            "\t\t\t\tend\r\n" +
            "\t\t\t\tif s_NeedsEdit then\r\n" +
            "\t\t\t\t\ts_Bp:MakeWritable()\r\n" +
            "\t\t\t\t\tlocal s_WriteConns = s_Bp.propertyConnections\r\n" +
            "\t\t\t\t\tfor i = #s_WriteConns, 1, -1 do\r\n" +
            "\t\t\t\t\t\tlocal l_Pc = s_WriteConns[i]\r\n" +
            "\t\t\t\t\t\tif l_Pc ~= nil and l_Pc.targetFieldId == ALTERNATE_VIEW_ENABLED_FIELD_ID and\r\n" +
            "\t\t\t\t\t\t\tl_Pc.source ~= nil and l_Pc.source:Is('UnlockComponentData') and\r\n" +
            "\t\t\t\t\t\t\tl_Pc.target ~= nil and l_Pc.target.instanceGuid ~= nil and\r\n" +
            "\t\t\t\t\t\t\ts_ZoomCamGuids[tostring(l_Pc.target.instanceGuid)] then\r\n" +
            "\t\t\t\t\t\t\ts_WriteConns:erase(i)\r\n" +
            "\t\t\t\t\t\tend\r\n" +
            "\t\t\t\t\tend\r\n" +
            "\t\t\t\tend\r\n" +
            "\t\t\tend)\r\n" +
            "\t\tend\r\n" +
            "\tend\r\n" +
            "end)\r\n";

        private const string ServerInitLua =
            "require('__shared/Config')\r\n" +
            "\r\n" +
            "local function _GetWeaponName(p_Giver, p_GiverInfo)\r\n" +
            "\tif p_GiverInfo ~= nil then\r\n" +
            "\t\tlocal s_Ok, s_Unlock = pcall(function() return p_GiverInfo.weaponUnlock end)\r\n" +
            "\t\tif s_Ok and s_Unlock ~= nil then\r\n" +
            "\t\t\tlocal s_OkName, s_Name = pcall(function() return s_Unlock.name end)\r\n" +
            "\t\t\tif s_OkName and type(s_Name) == 'string' and s_Name ~= '' then\r\n" +
            "\t\t\t\treturn s_Name:lower()\r\n" +
            "\t\t\tend\r\n" +
            "\t\tend\r\n" +
            "\tend\r\n" +
            "\tif p_Giver ~= nil and p_Giver.soldier ~= nil and p_Giver.soldier.weaponsComponent ~= nil then\r\n" +
            "\t\tlocal s_OkCur, s_Cur = pcall(function() return p_Giver.soldier.weaponsComponent.currentWeapon end)\r\n" +
            "\t\tif s_OkCur and s_Cur ~= nil and type(s_Cur.name) == 'string' and s_Cur.name ~= '' then\r\n" +
            "\t\t\treturn s_Cur.name:lower()\r\n" +
            "\t\tend\r\n" +
            "\tend\r\n" +
            "\treturn ''\r\n" +
            "end\r\n" +
            "\r\n" +
            "local function _ContainsAny(p_Text, p_Patterns)\r\n" +
            "\tfor i = 1, #p_Patterns do\r\n" +
            "\t\tif p_Text:find(p_Patterns[i], 1, true) ~= nil then\r\n" +
            "\t\t\treturn true\r\n" +
            "\t\tend\r\n" +
            "\tend\r\n" +
            "\treturn false\r\n" +
            "end\r\n" +
            "\r\n" +
            "local m_SemiSnipers = { 'svd', 'mk11', 'sks', 'm39ebr', 'm39', 'hk417', 'm417', 'qbu-88', 'qbu88' }\r\n" +
            "local m_Shotguns = { 'dao-12', 'dao12', 'jackhammer', 'mk3a1', 'saiga', 'spas12', 'usas', 'm1014', 'remington870', '870', 'm26' }\r\n" +
            "local m_LMGs = { 'l86', 'lsat', 'm249', 'm27iar', 'm60', 'mg36', 'pecheneg', 'pkp', 'qbb-95', 'qbb95', 'type88', 'rpk', 'm240' }\r\n" +
            "local m_Assault = { 'aek971', 'an94', 'ak74m', 'steyraug', 'aug', 'f2000', 'famas', 'g3a3', 'kh2002', 'l85a2', 'm16a4', 'm16a3', 'm16', 'm416', 'scar-l', 'scarl' }\r\n" +
            "local m_Carbines = { 'a91', 'acr', 'acw', 'aks74u', 'g36c', 'hk53', 'g53', 'm4a1', 'u_m4', '/m4', 'mtar', 'qbz-95', 'qbz95', 'scar-h', 'scarh', 'sg553' }\r\n" +
            "local m_PDWs = { 'asval', 'mp7', 'p90', 'pp-19', 'pp19', 'pp2000', 'ump45', 'mp5k', 'm5k', 'magpulpdr', 'pdr', 'crossbow', 'xbow' }\r\n" +
            "local m_Pistols = { 'glock17', 'glock18', 'm1911', 'm93r', 'mp412', 'rex', 'taurus44', 'mp443', '/m9', 'u_m9' }\r\n" +
            "local m_Knives = { 'knife', 'razor', 'acb' }\r\n" +
            "\r\n" +
            "local function _CheckBoltActionSniper(p_Name)\r\n" +
            "\tif p_Name:find('sv98', 1, true) ~= nil then\r\n" +
            "\t\treturn true, UserTweaksConfig.BoltSniperOneShot and UserTweaksConfig.OneShotSV98\r\n" +
            "\telseif p_Name:find('m40a5', 1, true) ~= nil then\r\n" +
            "\t\treturn true, UserTweaksConfig.BoltSniperOneShot and UserTweaksConfig.OneShotM40A5\r\n" +
            "\telseif p_Name:find('m98b', 1, true) ~= nil or p_Name:find('model98b', 1, true) ~= nil then\r\n" +
            "\t\treturn true, UserTweaksConfig.BoltSniperOneShot and UserTweaksConfig.OneShotM98B\r\n" +
            "\telseif p_Name:find('l96', 1, true) ~= nil then\r\n" +
            "\t\treturn true, UserTweaksConfig.BoltSniperOneShot and UserTweaksConfig.OneShotL96\r\n" +
            "\telseif p_Name:find('jng90', 1, true) ~= nil then\r\n" +
            "\t\treturn true, UserTweaksConfig.BoltSniperOneShot and UserTweaksConfig.OneShotJNG90\r\n" +
            "\tend\r\n" +
            "\treturn false, false\r\n" +
            "end\r\n" +
            "\r\n" +
            "Hooks:Install('Soldier:Damage', 90, function(p_HookCtx, p_Soldier, p_Info, p_GiverInfo)\r\n" +
            "\tif p_Soldier == nil or p_Soldier.player == nil or p_Info == nil or p_Info.damage <= 0.0 then\r\n" +
            "\t\treturn\r\n" +
            "\tend\r\n" +
            "\tif p_GiverInfo == nil or p_GiverInfo.giver == nil then\r\n" +
            "\t\treturn\r\n" +
            "\tend\r\n" +
            "\tlocal s_Giver = p_GiverInfo.giver\r\n" +
            "\tif s_Giver.onlineId == 0 then\r\n" +
            "\t\treturn\r\n" +
            "\tend\r\n" +
            "\tif p_Soldier.player == s_Giver or p_Soldier.player.teamId == s_Giver.teamId then\r\n" +
            "\t\treturn\r\n" +
            "\tend\r\n" +
            "\r\n" +
            "\tlocal s_WeaponName = _GetWeaponName(s_Giver, p_GiverInfo)\r\n" +
            "\tlocal s_IsMelee = false\r\n" +
            "\tpcall(function()\r\n" +
            "\t\tif p_GiverInfo.damageType == DamageType.Melee then\r\n" +
            "\t\t\ts_IsMelee = true\r\n" +
            "\t\tend\r\n" +
            "\tend)\r\n" +
            "\r\n" +
            "\tlocal s_IsBolt, s_OneShot = _CheckBoltActionSniper(s_WeaponName)\r\n" +
            "\tif s_IsBolt then\r\n" +
            "\t\tif s_OneShot then\r\n" +
            "\t\t\tp_Info.damage = math.max(p_Info.damage * (UserTweaksConfig.PlayerDamageBoltSniper or 1.0), 125.0)\r\n" +
            "\t\telse\r\n" +
            "\t\t\tp_Info.damage = p_Info.damage * (UserTweaksConfig.PlayerDamageBoltSniper or 1.0)\r\n" +
            "\t\tend\r\n" +
            "\t\tp_HookCtx:Pass(p_Soldier, p_Info, p_GiverInfo)\r\n" +
            "\t\treturn\r\n" +
            "\tend\r\n" +
            "\r\n" +
            "\tif _ContainsAny(s_WeaponName, m_SemiSnipers) then\r\n" +
            "\t\tp_Info.damage = p_Info.damage * (UserTweaksConfig.PlayerDamageSemiSniper or 1.0)\r\n" +
            "\t\tp_HookCtx:Pass(p_Soldier, p_Info, p_GiverInfo)\r\n" +
            "\t\treturn\r\n" +
            "\tend\r\n" +
            "\r\n" +
            "\tif s_IsMelee or _ContainsAny(s_WeaponName, m_Knives) then\r\n" +
            "\t\tp_Info.damage = p_Info.damage * (UserTweaksConfig.PlayerDamageKnife or 1.0)\r\n" +
            "\telseif _ContainsAny(s_WeaponName, m_Shotguns) then\r\n" +
            "\t\tp_Info.damage = p_Info.damage * (UserTweaksConfig.PlayerDamageShotgun or 1.0)\r\n" +
            "\telseif _ContainsAny(s_WeaponName, m_LMGs) then\r\n" +
            "\t\tp_Info.damage = p_Info.damage * (UserTweaksConfig.PlayerDamageLMG or 1.0)\r\n" +
            "\telseif _ContainsAny(s_WeaponName, m_Assault) then\r\n" +
            "\t\tp_Info.damage = p_Info.damage * (UserTweaksConfig.PlayerDamageAssault or 1.0)\r\n" +
            "\telseif _ContainsAny(s_WeaponName, m_Carbines) then\r\n" +
            "\t\tp_Info.damage = p_Info.damage * (UserTweaksConfig.PlayerDamageCarbine or 1.0)\r\n" +
            "\telseif _ContainsAny(s_WeaponName, m_PDWs) then\r\n" +
            "\t\tp_Info.damage = p_Info.damage * (UserTweaksConfig.PlayerDamagePDW or 1.0)\r\n" +
            "\telseif _ContainsAny(s_WeaponName, m_Pistols) then\r\n" +
            "\t\tp_Info.damage = p_Info.damage * (UserTweaksConfig.PlayerDamagePistol or 1.0)\r\n" +
            "\telseif s_Giver.inVehicle then\r\n" +
            "\t\tp_Info.damage = p_Info.damage * (UserTweaksConfig.PlayerDamageVehicles or 1.0)\r\n" +
            "\tend\r\n" +
            "\r\n" +
            "\tp_HookCtx:Pass(p_Soldier, p_Info, p_GiverInfo)\r\n" +
            "end)\r\n";

        private const string ClientInitLua =
            "require('__shared/Config')\r\n" +
            "\r\n" +
            "local function _EnsureCleanRenderFov()\r\n" +
            "\tpcall(function()\r\n" +
            "\t\tlocal s_Settings = ResourceManager:GetSettings('GameRenderSettings')\r\n" +
            "\t\tif s_Settings ~= nil then\r\n" +
            "\t\t\tlocal s_RenderSettings = GameRenderSettings(s_Settings)\r\n" +
            "\t\t\ts_RenderSettings.forceFov = -1.0\r\n" +
            "\t\t\ts_RenderSettings.fovMultiplier = 1.0\r\n" +
            "\t\tend\r\n" +
            "\tend)\r\n" +
            "end\r\n" +
            "\r\n" +
            "Events:Subscribe('Extension:Loaded', function() _EnsureCleanRenderFov() end)\r\n" +
            "Events:Subscribe('Level:Loaded', function() _EnsureCleanRenderFov() end)\r\n" +
            "Events:Subscribe('Level:Destroy', function() _EnsureCleanRenderFov() end)\r\n" +
            "Events:Subscribe('Extension:Unloading', function() _EnsureCleanRenderFov() end)\r\n";

        public static bool EnsureInstalled(string serverFolder, bool forceOverwriteScripts, out string errorMsg)
        {
            errorMsg = null;
            try
            {
                if (string.IsNullOrEmpty(serverFolder))
                {
                    errorMsg = "Server folder is not configured.";
                    return false;
                }

                string modRoot = Path.Combine(serverFolder, @"Admin\Mods\user-tweaks");
                string sharedDir = Path.Combine(modRoot, @"ext\Shared");
                string serverDir = Path.Combine(modRoot, @"ext\Server");
                string clientDir = Path.Combine(modRoot, @"ext\Client");

                Directory.CreateDirectory(sharedDir);
                Directory.CreateDirectory(serverDir);
                Directory.CreateDirectory(clientDir);

                WriteIfMissingOrForced(Path.Combine(modRoot, "mod.json"), ModJsonContent, forceOverwriteScripts);
                WriteIfMissingOrForced(Path.Combine(sharedDir, "__init__.lua"), SharedInitLua, forceOverwriteScripts);
                WriteIfMissingOrForced(Path.Combine(serverDir, "__init__.lua"), ServerInitLua, forceOverwriteScripts);
                WriteIfMissingOrForced(Path.Combine(clientDir, "__init__.lua"), ClientInitLua, forceOverwriteScripts);

                string cfgPath = Path.Combine(sharedDir, "Config.lua");
                if (!File.Exists(cfgPath))
                {
                    File.WriteAllText(cfgPath, BuildDefaultConfigLua(), Utf8NoBom);
                }

                return true;
            }
            catch (Exception ex)
            {
                errorMsg = ex.Message;
                return false;
            }
        }

        private static void WriteIfMissingOrForced(string path, string content, bool force)
        {
            if (force || !File.Exists(path))
            {
                File.WriteAllText(path, content, Utf8NoBom);
            }
        }

        private static string BuildDefaultConfigLua()
        {
            return
                "-- Configuracion gestionada por BF3 VU Server Studio\r\n" +
                "UserTweaksConfig = {\r\n" +
                "\tBoltSniperOneShot = true,\r\n" +
                "\tOneShotSV98 = true,\r\n" +
                "\tOneShotM40A5 = true,\r\n" +
                "\tOneShotM98B = true,\r\n" +
                "\tOneShotL96 = true,\r\n" +
                "\tOneShotJNG90 = true,\r\n" +
                "\tPlayerDamageAssault = 1.0,\r\n" +
                "\tPlayerDamageCarbine = 1.0,\r\n" +
                "\tPlayerDamageLMG = 1.0,\r\n" +
                "\tPlayerDamagePDW = 1.0,\r\n" +
                "\tPlayerDamageBoltSniper = 1.0,\r\n" +
                "\tPlayerDamageSemiSniper = 1.0,\r\n" +
                "\tPlayerDamageShotgun = 1.0,\r\n" +
                "\tPlayerDamagePistol = 1.0,\r\n" +
                "\tPlayerDamageKnife = 1.0,\r\n" +
                "\tPlayerDamageVehicles = 1.0,\r\n" +
                "\tEnableVehicleZoom = true,\r\n" +
                "\tVehicleZoomFactor = 2.5,\r\n" +
                "}\r\n";
        }
    }

    internal static class PortableStorage
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
        private static string cachedDataDir;

        public static string GetDataDirectory()
        {
            if (!string.IsNullOrEmpty(cachedDataDir))
            {
                return cachedDataDir;
            }

            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            if (CanWriteToDirectory(exeDir))
            {
                cachedDataDir = exeDir;
            }
            else
            {
                string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BF3VULauncher");
                Directory.CreateDirectory(appData);
                cachedDataDir = appData;
            }

            return cachedDataDir;
        }

        public static string GetConfigFilePath()
        {
            return Path.Combine(GetDataDirectory(), "launcher_config.ini");
        }

        public static string GetProfilesDirectory()
        {
            string dir = Path.Combine(GetDataDirectory(), "perfiles");
            try
            {
                Directory.CreateDirectory(dir);
            }
            catch
            {
            }
            return dir;
        }

        private static bool CanWriteToDirectory(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, ".write_test_" + Process.GetCurrentProcess().Id + ".tmp");
                File.WriteAllText(probe, "ok", Utf8NoBom);
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static Dictionary<string, string> ReadIni(string path)
        {
            Dictionary<string, string> dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return dict;

            try
            {
                string[] lines = File.ReadAllLines(path, Utf8NoBom);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k.Length > 0) dict[k] = v;
                }
            }
            catch
            {
            }

            return dict;
        }

        public static void WriteIni(string path, Dictionary<string, string> data)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# BF3 VU Server Studio - Portable Config");
            foreach (KeyValuePair<string, string> kv in data)
            {
                sb.Append(kv.Key).Append('=').AppendLine(kv.Value ?? "");
            }
            File.WriteAllText(path, sb.ToString(), Utf8NoBom);
        }

        public static string AutoDetectServerFolder()
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates = new string[]
            {
                Path.Combine(docs, @"Battlefield 3\Server"),
                Path.Combine(exeDir, "Server"),
                exeDir,
                @"C:\Battlefield 3\Server",
                @"C:\VUServer"
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                string c = candidates[i];
                if (Directory.Exists(Path.Combine(c, "Admin")) || File.Exists(Path.Combine(c, "server.key")))
                {
                    return c;
                }
            }

            return Path.Combine(docs, @"Battlefield 3\Server");
        }

        public static string AutoDetectVuExecutable(bool preferServerShortcutFallback)
        {
            // 1. Registro oficial de Venice Unleashed (funciona en cualquier PC y disco)
            string[] regPaths = new string[]
            {
                @"Software\Venice Unleashed",
                @"Software\VeniceUnleashed"
            };

            for (int i = 0; i < regPaths.Length; i++)
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(regPaths[i]))
                    {
                        if (key != null)
                        {
                            object val = key.GetValue("InstallPath");
                            if (val != null)
                            {
                                string exe = Path.Combine(val.ToString(), "vu.exe");
                                if (File.Exists(exe)) return exe;
                            }
                        }
                    }
                }
                catch
                {
                }
            }

            // 2. Ubicaciones estandar en cualquier PC Windows
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string startPrograms = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

            List<string> candidates = new List<string>();
            candidates.Add(Path.Combine(localAppData, @"VeniceUnleashed\client\vu.exe"));
            if (preferServerShortcutFallback)
            {
                candidates.Add(Path.Combine(startPrograms, @"Venice Unleashed\VU Server (30Hz).lnk"));
                candidates.Add(Path.Combine(startPrograms, @"Venice Unleashed\VU Server (60Hz).lnk"));
            }
            else
            {
                candidates.Add(Path.Combine(desktop, "VU Client.lnk"));
                candidates.Add(Path.Combine(startPrograms, @"Venice Unleashed\VU Client.lnk"));
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                if (File.Exists(candidates[i]))
                {
                    return candidates[i];
                }
            }

            return "";
        }

        public static int GetHardwareRecommendedBots(int mapPlayerSize)
        {
            int threads = Environment.ProcessorCount;
            int maxByMap = Math.Max(0, Math.Min(63, mapPlayerSize - 1));
            int cpuCap;
            if (threads <= 4) cpuCap = 34;
            else if (threads <= 8) cpuCap = 48;
            else cpuCap = 63;

            return Math.Min(maxByMap, cpuCap);
        }
    }

    internal static class Loc
    {
        public static string CurrentLang = "en";
        private static Dictionary<string, string[]> strings;
        private static Dictionary<string, string[]> mapNames;
        private static Dictionary<string, string[]> modeLocs;

        static Loc()
        {
            strings = new Dictionary<string, string[]>(StringComparer.Ordinal);
            mapNames = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            modeLocs = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            InitStrings();
            InitMaps();
            InitModes();
        }

        public static string DetectSystemLang()
        {
            try
            {
                string iso = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
                if (iso == "es" || iso == "pt" || iso == "de" || iso == "en") return iso;
            }
            catch
            {
            }
            return "en";
        }

        public static int LangIndex()
        {
            if (CurrentLang == "es") return 1;
            if (CurrentLang == "pt") return 2;
            if (CurrentLang == "de") return 3;
            return 0;
        }

        public static string GetFunBotsLanguageCode()
        {
            if (CurrentLang == "es") return "es_ES";
            if (CurrentLang == "pt") return "pt_PT";
            if (CurrentLang == "de") return "de_DE";
            return "en_EN";
        }

        public static string T(string key)
        {
            string[] arr;
            if (strings.TryGetValue(key, out arr))
            {
                int idx = LangIndex();
                if (idx >= 0 && idx < arr.Length && !string.IsNullOrEmpty(arr[idx])) return arr[idx];
                return arr[0];
            }
            return key;
        }

        public static string TF(string key, params object[] args)
        {
            return string.Format(CultureInfo.InvariantCulture, T(key), args);
        }

        public static string MapName(string code, string fallback)
        {
            string[] arr;
            if (mapNames.TryGetValue(code, out arr))
            {
                int idx = LangIndex();
                if (idx >= 0 && idx < arr.Length && !string.IsNullOrEmpty(arr[idx])) return arr[idx];
                return arr[0];
            }
            return fallback;
        }

        public static string ModeName(string code)
        {
            string[] arr;
            if (modeLocs.TryGetValue(code, out arr))
            {
                int idx = LangIndex();
                if (idx >= 0 && idx < arr.Length && !string.IsNullOrEmpty(arr[idx])) return arr[idx];
                return arr[0];
            }
            return code;
        }

        private static void A(string k, string en, string es, string pt, string de)
        {
            strings[k] = new string[] { en, es, pt, de };
        }

        private static void M(string code, string en, string es, string pt, string de)
        {
            mapNames[code] = new string[] { en, es, pt, de };
        }

        private static void G(string code, string en, string es, string pt, string de)
        {
            modeLocs[code] = new string[] { en, es, pt, de };
        }

        private static void InitMaps()
        {
            M("XP3_Desert", "Bandar Desert", "Desierto de Bandar", "Deserto de Bandar", "Bandar-W\u00fcste");
            M("XP3_Alborz", "Alborz Mountains", "Monta\u00f1as Alborz", "Montanhas Alborz", "Elburs-Gebirge");
            M("XP3_Shield", "Armored Shield", "Escudo Blindado", "Escudo Blindado", "Gepanzerter Schild");
            M("XP3_Valley", "Death Valley", "Valle de la Muerte", "Vale da Morte", "Tal des Todes");
            M("MP_007", "Caspian Border", "Frontera del Caspio", "Fronteira do C\u00e1spio", "Kaspische Grenze");
            M("MP_012", "Operation Firestorm", "Operaci\u00f3n Firestorm", "Opera\u00e7\u00e3o Firestorm", "Operation Firestorm");
            M("MP_018", "Kharg Island", "Isla de Kharg", "Ilha Kharg", "Insel Kharg");
            M("XP1_002", "Gulf of Oman", "Golfo de Om\u00e1n", "Golfo de Om\u00e3", "Golf von Oman");
            M("XP1_004", "Wake Island", "Isla Wake", "Ilha Wake", "Wake Island");
            M("XP1_001", "Strike at Karkand", "Ataque a Karkand", "Ataque a Karkand", "Angriff auf Karkand");
            M("XP1_003", "Sharqi Peninsula", "Pen\u00ednsula de Sharqi", "Pen\u00ednsula de Sharqi", "Sharqi-Halbinsel");
            M("XP5_001", "Operation Riverside", "Operaci\u00f3n Ribera", "Opera\u00e7\u00e3o Riverside", "Operation Flussufer");
            M("XP5_002", "Nebandan Flats", "Llanuras de Nebandan", "Plan\u00edcies de Nebandan", "Nebandan-Ebene");
            M("XP5_003", "Kiasar Railroad", "Ferrocarril de Kiasar", "Ferrovia de Kiasar", "Kiasar-Eisenbahn");
            M("XP5_004", "Sabalan Pipeline", "Oleoducto de Sabalan", "Oleoduto de Sabalan", "Sabalan-Pipeline");
            M("MP_Subway", "Operation Metro", "Operaci\u00f3n Metro", "Opera\u00e7\u00e3o Metr\u00f4", "Operation Metro");
            M("MP_001", "Grand Bazaar", "Gran Bazar", "Grande Bazar", "Gro\u00dfer Basar");
            M("MP_011", "Seine Crossing", "Cruce del Sena", "Travessia do Sena", "\u00dcberquerung der Seine");
            M("MP_003", "Tehran Highway", "Autopista de Teher\u00e1n", "Rodovia de Teer\u00e3", "Teheran-Schnellstra\u00dfe");
            M("MP_013", "Damavand Peak", "Picos de Damavand", "Pico Damavand", "Damavand-Gipfel");
            M("MP_017", "Noshahr Canals", "Canales de Noshahr", "Canais de Noshahr", "Noshahr-Kan\u00e4le");
            M("XP4_FD", "Markaz Monolith", "Monolito de Markaz", "Mon\u00f3lito de Markaz", "Markaz-Monolith");
            M("XP4_Parl", "Azadi Palace", "Palacio de Azadi", "Pal\u00e1cio Azadi", "Azadi-Palast");
            M("XP4_Quake", "Epicenter", "Epicentro", "Epicentro", "Epizentrum");
            M("XP4_Rubble", "Talah Market", "Mercado de Talah", "Mercado de Talah", "Talah-Markt");
            M("XP2_Skybar", "Ziba Tower", "Torre Ziba", "Torre Ziba", "Ziba-Turm");
            M("XP2_Factory", "Scrapmetal", "Metal Desechado", "Sucata", "Altmetall");
            M("XP2_Office", "Operation 925", "Operaci\u00f3n 925", "Opera\u00e7\u00e3o 925", "Operation 925");
            M("XP2_Palace", "Donya Fortress", "Fortaleza de Donya", "Fortaleza de Donya", "Festung Donya");
        }

        private static void InitModes()
        {
            G("ConquestLarge0", "Conquest Large", "Conquista Grande", "Conquista Grande", "Eroberung Gro\u00df");
            G("ConquestSmall0", "Conquest Small", "Conquista Peque\u00f1a", "Conquista Pequena", "Eroberung Klein");
            G("ConquestAssaultLarge0", "Conquest Assault Large", "Conquista Asalto Grande", "Conquista Assalto G.", "Eroberung-Sturm Gro\u00df");
            G("ConquestAssaultSmall0", "Conquest Assault Small", "Conquista Asalto Peque\u00f1a", "Conquista Assalto P.", "Eroberung-Sturm Klein");
            G("RushLarge0", "Rush", "Asalto", "Investida (Rush)", "Rush");
            G("TeamDeathMatch0", "Team Deathmatch", "Duelo por Equipos", "Mata-Mata em Equipe", "Team-Deathmatch");
            G("TeamDeathMatchC0", "TDM Close Quarters", "Duelo Cercano (CQ)", "TDM Curta Dist. (CQ)", "TDM Nahkampf (CQ)");
            G("Domination0", "Conquest Domination", "Dominaci\u00f3n (CQ)", "Domina\u00e7\u00e3o (CQ)", "Eroberung: Vorherrschaft");
            G("GunMaster0", "Gun Master", "Maestro Armero", "Mestre das Armas", "Waffenmeister");
            G("TankSuperiority0", "Tank Superiority", "Superioridad de Tanques", "Superioridade de Tanques", "Panzer-\u00dcberlegenheit");
            G("Scavenger0", "Scavenger", "Carro\u00f1ero", "Catador (Scavenger)", "Pl\u00fcnderer");
            G("CaptureTheFlag0", "Capture the Flag", "Capturar la Bandera", "Capture a Bandeira", "Capture the Flag");
            G("AirSuperiority0", "Air Superiority", "Superioridad A\u00e9rea", "Superioridade A\u00e9rea", "Luft\u00fcberlegenheit");
            G("SquadDeathMatch0", "Squad Deathmatch", "Duelo de Patrullas", "Mata-Mata Esquadr\u00e3o", "Squad-Deathmatch");
        }

        private static void InitStrings()
        {
            A("win_title", "BF3 VU Server Studio v2.1 - Universal Launcher", "BF3 VU Server Studio v2.1 - Launcher Universal", "BF3 VU Server Studio v2.1 - Launcher Universal", "BF3 VU Server Studio v2.1 - Universal Launcher");
            A("nav_0", "Match & Map", "Partida y Mapa", "Partida e Mapa", "Match & Karte");
            A("nav_1", "Bots & AI", "Bots e IA", "Bots e IA", "Bots & KI");
            A("nav_2", "Weapons & Damage", "Armas y Da\u00f1o", "Armas e Dano", "Waffen & Schaden");
            A("nav_3", "Live Control", "Control en Vivo", "Controle ao Vivo", "Live-Steuerung");
            A("nav_4", "Profiles", "Perfiles", "Perfis", "Profile");
            A("nav_5", "Paths & System", "Rutas y Sistema", "Caminhos e Sistema", "Pfade & System");

            A("title_0", "Match & Map", "Partida y Mapa", "Partida e Mapa", "Match & Karte");
            A("title_1", "Bots & Artificial Intelligence", "Bots e Inteligencia Artificial", "Bots e Intelig\u00eancia Artificial", "Bots & K\u00fcnstliche Intelligenz");
            A("title_2", "Weapons & Damage (Player vs Bots)", "Armas y Da\u00f1o (Jugador vs Bots)", "Armas e Dano (Jogador vs Bots)", "Waffen & Schaden (Spieler vs Bots)");
            A("title_3", "Live Server Control (RCON)", "Control en Vivo (RCON)", "Controle ao Vivo (RCON)", "Live-Serversteuerung (RCON)");
            A("title_4", "Saved Profiles", "Perfiles Guardados", "Perfis Salvos", "Gespeicherte Profile");
            A("title_5", "Paths, Performance & System", "Rutas, Rendimiento y Sistema", "Caminhos, Desempenho e Sistema", "Pfade, Leistung & System");

            A("sub_0", "29 maps (Base + 5 DLC), tickets, fast respawn, rules & zoom", "29 mapas (Base + 5 DLC), tickets, respawn r\u00e1pido, reglas y zoom", "29 mapas (Base + 5 DLC), tickets, respawn r\u00e1pido, regras e zoom", "29 Karten (Basis + 5 DLC), Tickets, Respawn, Regeln & Zoom");
            A("sub_1", "Bot count, calibrated AI, vehicle types, kits & weapons", "Cantidad de bots, IA calibrada, veh\u00edculos, clases y armas", "Quantidade de bots, IA calibrada, ve\u00edculos, classes e armas", "Bot-Anzahl, kalibrierte KI, Fahrzeuge, Klassen & Waffen");
            A("sub_2", "Tune your weapon damage (1-shot bolt snipers) vs bots", "Configur\u00e1 el da\u00f1o de tus armas (cerrojo 1-tiro) vs bots", "Configure o dano das suas armas (ferrolho 1-tiro) vs bots", "Spielerschaden (1-Schuss-Sniper) getrennt von Bots einstellen");
            A("sub_3", "Switch maps, restart rounds, chat & RCON without restarting", "Cambi\u00e1 mapas, reinici\u00e1 rondas, chat y RCON sin reiniciar", "Troque mapas, reinicie rodadas, chat e RCON sem reiniciar", "Karten wechseln, Runden neu starten, Chat & Live-RCON");
            A("sub_4", "Save and load full portable presets in 1 click (.ini)", "Guard\u00e1 y carg\u00e1 perfiles completos en 1 clic (.ini portables)", "Salve e carregue perfis completos em 1 clique (.ini port\u00e1teis)", "Komplette portable Profile mit 1 Klick speichern/laden (.ini)");
            A("sub_5", "Auto-detect on any PC, auto-close & built-in user-tweaks", "Auto-detecci\u00f3n en cualquier PC, auto-cierre y user-tweaks", "Auto-detec\u00e7\u00e3o em qualquer PC, auto-fechamento e user-tweaks", "Auto-Erkennung, Auto-Beenden & integrierter user-tweaks Mod");

            A("lbl_lang", "Language / Idioma:", "Idioma / Language:", "Idioma / Language:", "Sprache / Language:");
            A("side_sys", "SYSTEM & CONNECT", "SISTEMA Y CONEXI\u00d3N", "SISTEMA E CONEX\u00c3O", "SYSTEM & VERBINDUNG");
            A("side_cpu", "CPU: {0} threads", "CPU: {0} hilos", "CPU: {0} threads", "CPU: {0} Threads");
            A("side_tip", "Console (~): ~1ms ping", "Consola (~): ping ~1ms", "Console (~): ping ~1ms", "Konsole (~): ~1ms Ping");
            A("btn_copy_local", "Copy local connect", "Copiar connect local", "Copiar connect local", "Connect kopieren");
            A("lbl_profile_top", "Profile:", "Perfil:", "Perfil:", "Profil:");
            A("prof_custom", "(Custom)", "(Personalizado)", "(Personalizado)", "(Eigene)");
            A("btn_copy_ip", "Copy IP", "Copiar IP", "Copiar IP", "IP kop.");
            A("pill_off", "SERVER: STOPPED", "SERVER: DETENIDO", "SERVER: PARADO", "SERVER: GESTOPPT");
            A("pill_zeus", "SERVER: ZEUS...", "SERVER: ZEUS...", "SERVER: ZEUS...", "SERVER: ZEUS...");
            A("pill_on", "SERVER: ONLINE", "SERVER: EN L\u00cdNEA", "SERVER: ONLINE", "SERVER: ONLINE");
            A("btn_stop", "Stop Server", "Detener Server", "Parar Server", "Server stoppen");
            A("btn_save", "Save Config", "Guardar Config", "Salvar Config", "Speichern");
            A("btn_launch_both", "START SERVER + VU", "INICIAR SERVIDOR + VU", "INICIAR SERVER + VU", "SERVER + VU STARTEN");
            A("btn_launch_srv", "START SERVER ONLY", "INICIAR SOLO SERVIDOR", "INICIAR S\u00d3 SERVER", "NUR SERVER STARTEN");
            A("btn_wait_zeus", "ZEUS CONNECT ({0}s)", "CONECTANDO ZEUS ({0}s)", "CONECTANDO ZEUS ({0}s)", "ZEUS VERB. ({0}s)");
            A("btn_wait_map", "LOADING MAP ({0}s)", "CARGANDO MAPA ({0}s)", "CARREG. MAPA ({0}s)", "LADE KARTE ({0}s)");
            A("btn_wait_ready", "READY - OPENING ({0}s)", "LISTO - ABRIENDO ({0}s)", "PRONTO - ABRINDO ({0}s)", "BEREIT - START ({0}s)");

            // Page 0
            A("p0_c1", "MAP (BASE + 5 DLC), MODE, TICKETS & TIME", "MAPA (BASE + 5 DLC), MODO, TICKETS Y TIEMPO", "MAPA (BASE + 5 DLC), MODO, TICKETS E TEMPO", "KARTE (BASIS + 5 DLC), MODUS, TICKETS & ZEIT");
            A("f_all", "All (29)", "Todos (29)", "Todos (29)", "Alle (29)");
            A("f_64", "64 Pl. (15)", "64 Jug. (15)", "64 Jog. (15)", "64 Sp. (15)");
            A("f_32", "32 Pl. (10)", "32 Jug. (10)", "32 Jog. (10)", "32 Sp. (10)");
            A("f_16", "16 Pl. (4)", "16 Jug. (4)", "16 Jog. (4)", "16 Sp. (4)");
            A("p0_map", "Map sorted by player size (MapList.txt)", "Mapa ordenado por tama\u00f1o (MapList.txt)", "Mapa ordenado por tamanho (MapList.txt)", "Karte nach Gr\u00f6\u00dfe sortiert (MapList.txt)");
            A("p0_mode", "Compatible game mode", "Modo compatible", "Modo compat\u00edvel", "Kompatibler Spielmodus");
            A("p0_srvname", "Server name", "Nombre del servidor", "Nome do servidor", "Servername");
            A("p0_tickets", "Tickets / Score (%)", "Puntos / Tickets (%)", "Pontos / Tickets (%)", "Tickets / Punkte (%)");
            A("p0_time", "Round time (0=No limit)", "Tiempo partida (0=Sin l\u00edmite)", "Tempo rodada (0=Sem limite)", "Rundenzeit (0=Unbegrenzt)");
            A("p0_c2", "FAST RESPAWN & STATIC VEHICLE ZOOM", "RESPAWN R\u00c1PIDO Y ZOOM EST\u00c1TICO DE VEH\u00cdCULOS", "RESPAWN R\u00c1PIDO E ZOOM EST\u00c1TICO EM VE\u00cdCULOS", "SCHNELLER RESPAWN & STATISCHER FAHRZEUG-ZOOM");
            A("p0_veh_resp", "Vehicle respawn (%)", "Respawn veh\u00edculos (%)", "Respawn ve\u00edculos (%)", "Fahrzeug-Respawn (%)");
            A("p0_pl_resp", "Player respawn (%)", "Respawn jugador (%)", "Respawn jogador (%)", "Spieler-Respawn (%)");
            A("p0_zoom_chk", "Centered static zoom on ALL vehicles", "Zoom est\u00e1tico centrado en TODOS los veh\u00edculos", "Zoom est\u00e1tico centralizado em TODOS os ve\u00edculos", "Zentrierter statischer Zoom f\u00fcr ALLE Fahrzeuge");
            A("p0_zoom_lbl", "Zoom magnification:", "Aumento del zoom:", "Aumento do zoom:", "Zoom-Faktor:");
            A("p0_zoom_unit", "x  (1 click: RMB or Z key)", "x  (1 click: Click Der. o tecla Z)", "x  (1 clique: Bot\u00e3o Dir. ou Z)", "x  (1 Klick: Rechtsklick / Z)");
            A("p0_zoom_tip", "Uses native Frostbite 1st-person optics: crosshair-centered, instant toggle, zero shake.", "Usa \u00f3ptica nativa de Frostbite en 1ra persona: centrado en la mira, sin animaci\u00f3n ni sacudidas.", "Usa \u00f3ptica nativa Frostbite em 1\u00aa pessoa: centralizado na mira, sem anima\u00e7\u00e3o ou tremor.", "Nutzt native Frostbite 1P-Optik: exakt zentriert, sofortiger Toggle, kein Wackeln.");
            A("p0_c3", "QUICK MATCH RULES (Startup.txt)", "REGLAS R\u00c1PIDAS DE PARTIDA (Startup.txt)", "REGRAS R\u00c1PIDAS DA PARTIDA (Startup.txt)", "SCHNELLE MATCH-REGELN (Startup.txt)");
            A("rule_norm", "Normal", "Normal", "Normal", "Normal");
            A("rule_hc", "Hardcore", "Hardcore", "Hardcore", "Hardcore");
            A("rule_inf", "Infantry Only", "Solo Infanter\u00eda", "S\u00f3 Infantaria", "Nur Infanterie");
            A("chk_regen", "Health regeneration (vars.regenerateHealth)", "Regeneraci\u00f3n de salud (vars.regenerateHealth)", "Regenera\u00e7\u00e3o de vida (vars.regenerateHealth)", "Lebensregeneration (vars.regenerateHealth)");
            A("chk_killcam", "Kill camera (vars.killCam)", "C\u00e1mara de muerte (vars.killCam)", "C\u00e2mera de morte (vars.killCam)", "Kill-Kamera (vars.killCam)");
            A("chk_minimap", "Minimap visible (vars.miniMap)", "Minimapa visible (vars.miniMap)", "Minimapa vis\u00edvel (vars.miniMap)", "Minikarte sichtbar (vars.miniMap)");
            A("chk_ff", "Friendly fire (vars.friendlyFire)", "Fuego amigo (vars.friendlyFire)", "Fogo amigo (vars.friendlyFire)", "Teambeschuss (vars.friendlyFire)");
            A("chk_veh_allow", "Allow vehicles on map (vars.vehicleSpawnAllowed)", "Permitir veh\u00edculos en el mapa (vars.vehicleSpawnAllowed)", "Permitir ve\u00edculos no mapa (vars.vehicleSpawnAllowed)", "Fahrzeuge erlauben (vars.vehicleSpawnAllowed)");
            A("chk_unlock", "Unlock all weapons & optics (vars.unlockMode all)", "Desbloquear todas las armas y miras (vars.unlockMode all)", "Desbloquear todas armas e miras (vars.unlockMode all)", "Alle Waffen freischalten (vars.unlockMode all)");
            A("p0_c4", "CURRENT SUMMARY & QUICK SHORTCUTS", "RESUMEN ACTUAL Y ACCESOS R\u00c1PIDOS", "RESUMO ATUAL E ATALHOS R\u00c1PIDOS", "AKTUELLE \u00dcBERSICHT & SCHNELLZUGRIFF");
            A("btn_go_bots", "Bots & AI ->", "Bots e IA ->", "Bots e IA ->", "Bots & KI ->");
            A("btn_go_dmg", "Weapons / Sniper ->", "Armas / Franco ->", "Armas / Sniper ->", "Waffen / Sniper ->");
            A("btn_go_rcon", "Live RCON ->", "RCON en Vivo ->", "RCON ao Vivo ->", "Live RCON ->");

            // Page 1
            A("p1_c1", "BOT COUNT, BOT VEHICLES & F12 MENU", "CANTIDAD, VEH\u00cdCULOS DE BOTS Y MEN\u00da F12", "QUANTIDADE, VE\u00cdCULOS DE BOTS E MENU F12", "BOT-ANZAHL, BOT-FAHRZEUGE & F12-MEN\u00dc");
            A("p1_bots_lbl", "Initial bot count (0 - 63):", "Cantidad inicial de bots (0 - 63):", "Quantidade inicial de bots (0 - 63):", "Start-Anzahl Bots (0 - 63):");
            A("p1_both", "Both teams (BothTeams)", "Ambos equipos (BothTeams)", "Ambos times (BothTeams)", "Beide Teams (BothTeams)");
            A("p1_head", "Aim for head", "Apuntar a la cabeza", "Mirar na cabe\u00e7a", "Auf Kopf zielen");
            A("p1_f12", "In-game F12 menu for everyone (IgnorePermissions)", "Men\u00fa en partida F12 sin permisos (IgnorePermissions)", "Menu F12 no jogo sem permiss\u00f5es (IgnorePermissions)", "F12-Men\u00fc f\u00fcr alle im Spiel (IgnorePermissions)");
            A("p1_veh_sub", "Separate control of vehicles bots can drive:", "Control separado de veh\u00edculos que usan los bots:", "Controle separado de ve\u00edculos usados pelos bots:", "Getrennte Fahrzeugsteuerung f\u00fcr Bots:");
            A("p1_land", "Ground (Tanks / Jeeps / AA)", "Terrestres (Tanques / Jeeps / AA)", "Terrestres (Tanques / Jipes / AA)", "Boden (Panzer / Jeeps / AA)");
            A("p1_heli", "Helicopters", "Helic\u00f3pteros", "Helic\u00f3pteros", "Helikopter");
            A("p1_jets", "Planes / Jets (UseJets)", "Aviones / Jets (UseJets)", "Avi\u00f5es / Jatos (UseJets)", "Flugzeuge / Jets (UseJets)");
            A("p1_c2", "BOT CLASSES, WEAPONS & BEHAVIOR", "CLASES, ARMAS Y COMPORTAMIENTO DE BOTS", "CLASSES, ARMAS E COMPORTAMENTO DOS BOTS", "BOT-KLASSEN, WAFFEN & VERHALTEN");
            A("p1_kit", "Bot class (BotKit):", "Clase de bots (BotKit):", "Classe dos bots (BotKit):", "Bot-Klasse (BotKit):");
            A("p1_weap", "Active weapon (BotWeapon):", "Arma activa (BotWeapon):", "Arma ativa (BotWeapon):", "Aktive Waffe (BotWeapon):");
            A("p1_wset", "Class weapon set:", "Set de armas por clase:", "Conjunto de armas:", "Klassen-Waffenset:");
            A("p1_revive", "Bots revive (BotsRevive)", "Bots reviven (BotsRevive)", "Bots revivem (BotsRevive)", "Bots beleben wieder");
            A("p1_nade", "Bots throw grenades", "Bots tiran granadas", "Bots jogam granadas", "Bots werfen Granaten");
            A("p1_deploy", "Bots drop medkits & ammo (BotsDeploy)", "Bots tiran botiqu\u00edn y munici\u00f3n (BotsDeploy)", "Bots soltam kits m\u00e9dicos/muni\u00e7\u00e3o (BotsDeploy)", "Bots werfen Medkits & Munition ab (BotsDeploy)");
            A("p1_c3", "AI DIFFICULTY & CALIBRATION (fun-bots)", "DIFICULTAD Y CALIBRACI\u00d3N DE IA (fun-bots)", "DIFICULDADE E CALIBRA\u00c7\u00c3O DE IA (fun-bots)", "KI-SCHWIERIGKEIT & KALIBRIERUNG (fun-bots)");
            A("diff_ve", "Very Easy", "Muy F\u00e1cil", "Muito F\u00e1cil", "Sehr Leicht");
            A("diff_e", "Easy", "F\u00e1cil", "F\u00e1cil", "Leicht");
            A("diff_m", "Medium", "Media", "M\u00e9dia", "Mittel");
            A("diff_h", "Hard", "Dif\u00edcil", "Dif\u00edcil", "Schwer");
            A("p1_aim", "General aim error (mrad):", "Error punter\u00eda general (mrad):", "Erro de mira geral (mrad):", "Zielungenauigkeit (mrad):");
            A("p1_sniper", "Sniper aim error (mrad):", "Error punter\u00eda Sniper (mrad):", "Erro de mira Sniper (mrad):", "Sniper-Ungenauigkeit (mrad):");
            A("p1_first", "First shot delay (sec):", "Demora del 1er disparo (seg):", "Atraso do 1\u00ba tiro (seg):", "Erster-Schuss-Verz\u00f6gerung (s):");
            A("p1_react", "Extra reaction time (sec):", "Tiempo de reacci\u00f3n extra (seg):", "Tempo de rea\u00e7\u00e3o extra (seg):", "Extra-Reaktionszeit (s):");
            A("p1_recoil", "Bot recoil control (0 to 1):", "Control de retroceso bots (0 a 1):", "Controle de recuo bots (0 a 1):", "Bot-R\u00fccksto\u00dfkontrolle (0-1):");
            A("p1_dmg", "General bot damage (0 to 2):", "Da\u00f1o general de bots (0 a 2):", "Dano geral dos bots (0 a 2):", "Allg. Bot-Schaden (0-2):");
            A("p1_info", "Each preset automatically calibrates 20+ real fun-bots parameters:\n- Infantry, sniper, LMG and vehicle accuracy (tanks, AA, choppers, jets).\n- Vision FOV, max shooting distance and recoil control.\n- Clears mod.db cache on save so every change and F12 menu always apply.", "Cada preset ajusta autom\u00e1ticamente m\u00e1s de 20 par\u00e1metros reales de fun-bots:\n- Precisi\u00f3n de infanter\u00eda, snipers, LMGs y veh\u00edculos (tanques, AA, helis, jets).\n- Campo visual (FOV), distancia m\u00e1xima de disparo y control de retroceso.\n- Al guardar limpia el cach\u00e9 de mod.db para que los cambios y F12 siempre apliquen.", "Cada preset calibra automaticamente mais de 20 par\u00e2metros reais do fun-bots:\n- Precis\u00e3o de infantaria, snipers, LMGs e ve\u00edculos (tanques, AA, helis, jatos).\n- Campo de vis\u00e3o (FOV), dist\u00e2ncia m\u00e1xima de tiro e controle de recuo.\n- Ao salvar limpa o cache do mod.db para aplicar tudo e o menu F12.", "Jedes Preset kalibriert \u00fcber 20 echte fun-bots-Parameter:\n- Pr\u00e4zision f\u00fcr Infanterie, Sniper, LMGs & Fahrzeuge (Panzer, AA, Helis, Jets).\n- Sichtfeld (FOV), maximale Schussweite und R\u00fccksto\u00dfkontrolle.\n- Leert beim Speichern den mod.db-Cache f\u00fcr sofortige Wirkung & F12-Men\u00fc.");
            A("p1_go_dmg", "Configure detailed weapon damages (Player vs Bots) ->", "Configurar da\u00f1os detallados (Tus Armas / Bots) ->", "Configurar danos detalhados (Suas Armas / Bots) ->", "Waffenschaden im Detail einstellen (Spieler vs Bots) ->");

            // Page 2
            A("p2_c1", "YOUR WEAPONS (PLAYER ONLY - DOES NOT AFFECT BOTS)", "TUS ARMAS (SOLO JUGADOR - NO AFECTA A BOTS)", "SUAS ARMAS (S\u00d3 JOGADOR - N\u00c3O AFETA BOTS)", "DEINE WAFFEN (NUR SPIELER - KEINE BOTS)");
            A("p2_oneshot", "Bolt-action snipers (1 shot & cycle) = 1-shot kill", "Francos de cerrojo (1 tiro y recarga) = 1 tiro 1 baja", "Snipers de ferrolho (1 tiro e recarga) = 1 tiro 1 abate", "Repetier-Sniper = 1-Schuss-Kill (One-Shot)");
            A("p2_semi", "Excludes semi-auto DMRs (SVD, MK11, SKS, M39, M417, QBU-88).", "Excluye semiautom\u00e1ticos (SVD, MK11, SKS, M39, M417, QBU-88).", "Exclui semiautom\u00e1ticos (SVD, MK11, SKS, M39, M417, QBU-88).", "Ohne Halbautomaten (SVD, MK11, SKS, M39, M417, QBU-88).");
            A("p2_pl_hdr", "Player damage multipliers (1.0 = normal, 2.0 = double):", "Multiplicadores de da\u00f1o del jugador (1.0 = normal, 2.0 = doble):", "Multiplicadores de dano do jogador (1.0 = normal, 2.0 = dobro):", "Spieler-Schadensmultiplikatoren (1.0 = normal, 2.0 = doppelt):");
            A("w_assault", "Assault Rifles:", "Rifles Asalto:", "Rifles Assalto:", "Sturmgewehre:");
            A("w_carbine", "Carbines:", "Carabinas:", "Carabinas:", "Karabiner:");
            A("w_lmg", "LMGs:", "Ametrall. LMG:", "Metralh. LMG:", "LMGs:");
            A("w_pdw", "PDWs / SMGs:", "Subfusiles PDW:", "Submetralh. PDW:", "PDWs / MPs:");
            A("w_bolt", "Bolt Snipers:", "Franco Cerrojo:", "Sniper Ferrolho:", "Repetier-Sniper:");
            A("w_semi", "Semi Snipers:", "Franco Semiauto:", "Sniper Semiauto:", "DMR / Halbauto:");
            A("w_shotgun", "Shotguns:", "Escopetas:", "Espingardas:", "Schrotflinten:");
            A("w_pistol", "Pistols:", "Pistolas:", "Pistolas:", "Pistolen:");
            A("w_knife", "Knife:", "Cuchillo:", "Faca:", "Messer:");
            A("w_pl_veh", "Your Vehicles:", "Tus Veh\u00edculos:", "Seus Ve\u00edculos:", "Deine Fahrzeuge:");
            A("p2_pl_tip", "Applies exclusively to human players via the built-in user-tweaks mod. Bots never receive these bonuses.", "Aplica exclusivamente a jugadores humanos mediante el mod user-tweaks incorporado. Los bots jam\u00e1s reciben estos bonos.", "Aplica-se apenas a jogadores humanos pelo mod user-tweaks embutido. Bots nunca recebem esses b\u00f4nus.", "Gilt ausschlie\u00dflich f\u00fcr menschliche Spieler \u00fcber den integrierten user-tweaks Mod.");
            A("p2_reset_pl", "Reset player weapons to 1.00x (Normal)", "Restaurar tus armas a 1.00x (Normal)", "Restaurar suas armas para 1.00x (Normal)", "Spielerwaffen auf 1.00x zur\u00fccksetzen");
            A("p2_c2", "GLOBAL SERVER & BOT DAMAGE", "DA\u00d1O GLOBAL DEL SERVIDOR Y DE LOS BOTS", "DANO GLOBAL DO SERVIDOR E DOS BOTS", "GLOBALER SERVER- & BOT-SCHADEN");
            A("p2_glob", "Global bullet damage (vars.bulletDamage %):", "Da\u00f1o global de balas (vars.bulletDamage %):", "Dano global de balas (vars.bulletDamage %):", "Globaler Kugelschaden (vars.bulletDamage %):");
            A("p2_glob_hint", "100% = normal | 125% = hardcore | affects everyone", "100% = normal | 125% = hardcore | afecta a todos", "100% = normal | 125% = hardcore | afeta a todos", "100% = normal | 125% = Hardcore | gilt f\u00fcr alle");
            A("p2_bot_hdr", "Damage dealt by BOTS per category (0.0 to 2.0):", "Da\u00f1o que infligen los BOTS por arma (0.0 a 2.0):", "Dano causado pelos BOTS por arma (0.0 a 2.0):", "Schaden von BOTS pro Kategorie (0.0 bis 2.0):");
            A("wb_assault", "Assault (Bots):", "Asalto (Bots):", "Assalto (Bots):", "Sturm (Bots):");
            A("wb_sniper", "Snipers (Bots):", "Snipers (Bots):", "Snipers (Bots):", "Sniper (Bots):");
            A("wb_veh", "Vehicles:", "Veh\u00edculos:", "Ve\u00edculos:", "Fahrzeuge:");
            A("p2_bot_tip", "If bots kill you too fast with vehicles or snipers, lower just those categories here without weakening your own weapons.", "Si los bots te matan muy r\u00e1pido con veh\u00edculos o snipers, pod\u00e9s bajar solo esas categor\u00edas aqu\u00ed sin debilitar tus armas.", "Se bots matam r\u00e1pido demais com ve\u00edculos ou snipers, reduza s\u00f3 essas categorias aqui sem enfraquecer suas armas.", "Wenn Bots mit Fahrzeugen oder Snipern zu stark sind, senke hier nur diese Kategorien.");
            A("p2_sync_bot", "Match all bot categories to general AI damage", "Igualar todos los bots al da\u00f1o general de IA", "Igualar todos os bots ao dano geral de IA", "Alle Bots an allg. KI-Schaden angleichen");

            // Page 3
            A("p3_c1", "REAL-TIME SERVER STATUS (LOCAL RCON)", "ESTADO DEL SERVIDOR EN TIEMPO REAL (RCON LOCAL)", "STATUS DO SERVIDOR EM TEMPO REAL (RCON LOCAL)", "ECHTZEIT-SERVERSTATUS (LOKALES RCON)");
            A("p3_refresh", "Refresh now", "Actualizar ahora", "Atualizar agora", "Aktualisieren");
            A("p3_autoref", "Auto-refresh", "Auto-actualizar", "Auto-atualizar", "Auto-Update");
            A("p3_c2", "LIVE QUICK ACTIONS (NO SERVER RESTART NEEDED)", "ACCIONES R\u00c1PIDAS EN VIVO (SIN REINICIAR EL SERVIDOR)", "A\u00c7\u00d5ES R\u00c1PIDAS AO VIVO (SEM REINICIAR O SERVIDOR)", "LIVE-SCHNELLAKTIONEN (OHNE SERVER-NEUSTART)");
            A("p3_chgmap", "Switch to Selected Map Now", "Cambiar al Mapa Elegido Ahora", "Mudar para Mapa Escolhido Agora", "Gew\u00e4hlte Karte sofort laden");
            A("p3_restart", "Restart Current Round", "Reiniciar Ronda Actual", "Reiniciar Rodada Atual", "Runde neu starten");
            A("p3_next", "Next Round", "Siguiente Ronda", "Pr\u00f3xima Rodada", "N\u00e4chste Runde");
            A("p3_shut", "Clean Server Shutdown", "Apagar Server Limpio", "Desligar Server Limpo", "Server sauber beenden");
            A("p3_chat", "Chat broadcast:", "Anuncio al chat:", "Aviso no chat:", "Chat-Nachricht:");
            A("p3_say", "Send to Chat", "Enviar al Chat", "Enviar ao Chat", "In Chat senden");
            A("p3_copy", "Copy connect 127.0.0.1", "Copiar connect 127.0.0.1", "Copiar connect 127.0.0.1", "Connect 127.0.0.1 kop.");
            A("p3_c3", "INTERACTIVE RCON CONSOLE", "CONSOLA RCON INTERACTIVA", "CONSOLE RCON INTERATIVO", "INTERAKTIVE RCON-KONSOLE");
            A("p3_send", "Send RCON", "Enviar RCON", "Enviar RCON", "RCON senden");

            // Page 4
            A("p4_c1", "SAVED PROFILES ON THIS PC (1 CLICK)", "PERFILES GUARDADOS EN ESTA PC (1 CLIC)", "PERFIS SALVOS NESTE PC (1 CLIQUE)", "GESPEICHERTE PROFILE (1 KLICK)");
            A("p4_name", "Profile name to save / load:", "Nombre del perfil a guardar / cargar:", "Nome do perfil para salvar / carregar:", "Profilname zum Speichern / Laden:");
            A("p4_load", "Load Profile", "Cargar Perfil", "Carregar Perfil", "Profil laden");
            A("p4_save", "Save / Update", "Guardar / Actualizar", "Salvar / Atualizar", "Speichern");
            A("p4_del", "Delete Profile", "Eliminar Perfil", "Excluir Perfil", "Profil l\u00f6schen");
            A("p4_dir", "Open Profiles Folder", "Abrir Carpeta Perfiles", "Abrir Pasta Perfis", "Profilordner \u00f6ffnen");
            A("p4_c2", "READY-TO-PLAY TEMPLATES (1 CLICK)", "PLANTILLAS LISTAS PARA USAR (1 CLIC)", "MODELOS PRONTOS PARA USAR (1 CLIQUE)", "FERTIGE VORLAGEN (1 KLICK)");
            A("p4_t1", "ARMORED 64 PLAYERS (Armored Shield)\nTickets 400% | Veh. Resp. 35% | Zoom 3x | Easy Bots | 1-Shot", "BLINDADOS 64 JUGADORES (Escudo Blindado)\nTickets 400% | Resp. Veh. 35% | Zoom 3x | Bots F\u00e1cil | 1-Tiro", "BLINDADOS 64 JOGADORES (Escudo Blindado)\nTickets 400% | Resp. Ve\u00edc. 35% | Zoom 3x | Bots F\u00e1cil | 1-Tiro", "PANZERSCHLACHT 64 SPIELER (Gep. Schild)\nTickets 400% | Veh.-Resp. 35% | Zoom 3x | Bots Leicht | 1-Schuss");
            A("p4_t2", "METRO CHAOS (Infantry Only 32 Players)\nNo vehicles | Tickets 350% | Fast respawn 25% | No shotguns", "INFIERNO EN METRO (Solo Infanter\u00eda 32 Jug.)\nSin veh\u00edculos | Tickets 350% | Respawn 25% | Sin escopetas", "CAOS NO METR\u00d4 (S\u00f3 Infantaria 32 Jog.)\nSem ve\u00edculos | Tickets 350% | Respawn 25% | Sem espingardas", "METRO CHAOS (Nur Infanterie 32 Spieler)\nKeine Fahrz. | Tickets 350% | Respawn 25% | Ohne Schrotflinten");
            A("p4_t3", "TACTICAL HARDCORE + 1-SHOT SNIPER (Caspian 64)\nNo minimap/KillCam | Dmg 125% | Medium Bots | Bolt 1-Shot", "T\u00c1CTICO HARDCORE + FRANCO 1-TIRO (Caspio 64)\nSin minimapa/KillCam | Da\u00f1o 125% | Bots Media | Cerrojo 1-tiro", "T\u00c1TICO HARDCORE + SNIPER 1-TIRO (C\u00e1spio 64)\nSem minimapa/KillCam | Dano 125% | Bots M\u00e9dia | Ferrolho 1-tiro", "TAKTIK HARDCORE + 1-SCHUSS SNIPER (Kaspisch 64)\nOhne Minikarte/KillCam | Dmg 125% | Bots Mittel | 1-Schuss");
            A("p4_note", "100% PORTABLE PROFILES:\n\n- Each profile stores map, mode, tickets, time, respawn, match rules, zoom, bot count/difficulty, vehicle/kit/weapon limits and all damage settings.\n\n- Saved as lightweight .ini files inside the 'perfiles' folder next to the app, easy to share across PCs.\n\n- You can also switch profiles from the top bar on any tab.", "PERFILES 100% PORTABLES:\n\n- Cada perfil guarda mapa, modo, tickets, tiempo, respawn, reglas, zoom, cantidad y dificultad de bots, veh\u00edculos/clases/armas y todos los da\u00f1os (jugador y bots).\n\n- Se guardan como archivos .ini livianos dentro de la carpeta 'perfiles' junto al programa, listos para compartir entre PCs.\n\n- Tambi\u00e9n pod\u00e9s cambiar de perfil desde la barra superior en cualquier pesta\u00f1a.", "PERFIS 100% PORT\u00c1TEIS:\n\n- Cada perfil salva mapa, modo, tickets, tempo, respawn, regras, zoom, quantidade/dificuldade de bots, ve\u00edculos/classes/armas e todos os danos.\n\n- Salvos como arquivos .ini leves na pasta 'perfiles' ao lado do programa, prontos para compartilhar entre PCs.\n\n- Tamb\u00e9m \u00e9 poss\u00edvel trocar de perfil pela barra superior em qualquer aba.", "100% PORTABLE PROFILE:\n\n- Jedes Profil speichert Karte, Modus, Tickets, Zeit, Respawn, Regeln, Zoom, Bot-Menge/KI, Fahrzeuge/Klassen/Waffen und alle Schadenswerte.\n\n- Werden als kleine .ini-Dateien im Ordner 'perfiles' gespeichert und lassen sich einfach zwischen PCs teilen.\n\n- Schneller Profilwechsel auch jederzeit oben in der Kopfzeile.");

            // Page 5
            A("p5_c1", "PORTABLE PATHS (AUTO-DETECTED ON ANY PC)", "RUTAS PORTABLES (AUTO-DETECTADAS EN CUALQUIER PC)", "CAMINHOS PORT\u00c1TEIS (AUTO-DETECTADOS EM QUALQUER PC)", "PORTABLE PFADE (AUTO-ERKANNT AUF JEDEM PC)");
            A("p5_srvdir", "Server Folder (Instance):", "Carpeta Servidor (Instance):", "Pasta Servidor (Instance):", "Server-Ordner (Instance):");
            A("p5_btn_dir", "Folder...", "Carpeta...", "Pasta...", "Ordner...");
            A("p5_btn_auto", "Auto-detect", "Auto-detectar", "Auto-detectar", "Auto-Suche");
            A("p5_srvexe", "VU Server Executable:", "Ejecutable Servidor VU:", "Execut\u00e1vel Servidor VU:", "VU Server (.exe/.lnk):");
            A("p5_vuexe", "VU Client Executable:", "Ejecutable Cliente VU:", "Execut\u00e1vel Cliente VU:", "VU Client (.exe/.lnk):");
            A("p5_browse", "Browse...", "Buscar...", "Procurar...", "Suchen...");
            A("p5_gport", "Game Port:", "Puerto Juego:", "Porta Jogo:", "Spiel-Port:");
            A("p5_rport", "RCON Port:", "Puerto RCON:", "Porta RCON:", "RCON-Port:");
            A("p5_rpwd", "RCON Pass (Startup.txt):", "Clave RCON (Startup.txt):", "Senha RCON (Startup.txt):", "RCON-Pass (Startup.txt):");
            A("p5_c2", "LAUNCH, ANTI-PING & AUTO-SHUTDOWN", "INICIO, ANTI-PING Y CIERRE AUTOM\u00c1TICO", "IN\u00cdCIO, ANTI-PING E FECHAMENTO AUTOM\u00c1TICO", "START, ANTI-PING & AUTO-BEENDEN");
            A("p5_antilag", "Anti-Lag / Low Ping (30Hz + Headless + 512 nodes)", "Anti-Lag / Sin Ping (30Hz + Headless + 512 nodos)", "Anti-Lag / Sem Ping (30Hz + Headless + 512 n\u00f3s)", "Anti-Lag / Wenig Ping (30Hz + Headless + 512 Nodes)");
            A("p5_launchvu", "Open VU Client once server connects to Zeus", "Abrir Cliente VU cuando el server conecte a Zeus", "Abrir Cliente VU quando servidor conectar ao Zeus", "VU Client \u00f6ffnen sobald Server mit Zeus verbunden ist");
            A("p5_maxwait", "Max Zeus wait timeout:", "Espera m\u00e1xima conexi\u00f3n Zeus:", "Espera m\u00e1xima conex\u00e3o Zeus:", "Max. Zeus-Wartezeit:");
            A("p5_sec", "sec", "seg", "seg", "Sek");
            A("p5_autoclose", "Auto-stop VU Server when VU Client closes", "Cerrar Servidor autom\u00e1ticamente al cerrar Cliente VU", "Fechar Servidor automaticamente ao fechar Cliente VU", "VU Server automatisch beenden wenn VU Client schlie\u00dft");
            A("p5_perftip", "Server runs at Normal priority so it never starves VU Client's Zeus heartbeat on 4-thread CPUs, and shuts down automatically when you exit VU.", "El servidor corre a prioridad Normal para no cortar el heartbeat de Zeus en CPUs de 4 hilos, y al cerrar VU se apaga solo para liberar RAM y CPU.", "O servidor roda em prioridade Normal para n\u00e3o cortar o heartbeat do Zeus em CPUs de 4 threads, e fecha sozinho ao sair do VU.", "Der Server l\u00e4uft mit normaler Priorit\u00e4t (stabiler Zeus-Heartbeat auf 4-Thread-CPUs) und beendet sich beim Schlie\u00dfen von VU selbst.");
            A("p5_c3", "PC DIAGNOSTICS & BUILT-IN MOD", "DIAGN\u00d3STICO EN ESTA PC Y MOD INCORPORADO", "DIAGN\u00d3STICO NESTE PC E MOD EMBUTIDO", "PC-DIAGNOSE & INTEGRIERTER MOD");
            A("p5_rescan", "Rescan PC", "Re-escanear PC", "Re-escanear PC", "PC pr\u00fcfen");
            A("p5_install", "Install / Repair user-tweaks", "Instalar / Reparar user-tweaks", "Instalar / Reparar user-tweaks", "user-tweaks installieren");

            // Bot dropdown items
            A("kit_0", "All (Random)", "Todas (Aleatorio)", "Todas (Aleat\u00f3rio)", "Alle (Zuf\u00e4llig)");
            A("kit_1", "Assault Only", "Solo Asalto", "S\u00f3 Assalto", "Nur Sturmsoldat");
            A("kit_2", "Engineer Only", "Solo Ingeniero", "S\u00f3 Engenheiro", "Nur Pionier");
            A("kit_3", "Support Only", "Solo Apoyo (Support)", "S\u00f3 Suporte", "Nur Versorgung");
            A("kit_4", "Recon (Snipers) Only", "Solo Recon (Francos)", "S\u00f3 Batedor (Snipers)", "Nur Aufkl\u00e4rer (Sniper)");

            A("weap_0", "Auto (All weapons)", "Autom\u00e1tico (Todas)", "Autom\u00e1tico (Todas)", "Auto (Alle Waffen)");
            A("weap_1", "Primary Weapon Only", "Solo Arma Primaria", "S\u00f3 Arma Prim\u00e1ria", "Nur Prim\u00e4rwaffe");
            A("weap_2", "Pistol Only", "Solo Pistola", "S\u00f3 Pistola", "Nur Pistole");
            A("weap_3", "Knife Only", "Solo Cuchillo", "S\u00f3 Faca", "Nur Messer");
            A("weap_4", "Grenades Only", "Solo Granadas", "S\u00f3 Granadas", "Nur Granaten");

            A("wset_0", "Custom (Default)", "Personalizado (Default)", "Personalizado (Padr\u00e3o)", "Benutzerdef. (Standard)");
            A("wset_1", "Class only (No shotguns)", "Solo clase (Sin escopetas)", "S\u00f3 classe (Sem espingardas)", "Nur Klasse (Ohne Schrot)");
            A("wset_2", "Class + PDW (No shotguns)", "Clase + PDW (Sin escopetas)", "Classe + PDW (Sem esping.)", "Klasse + PDW (Ohne Schrot)");
            A("wset_3", "PDWs / SMGs Only", "Solo PDW / Subfusiles", "S\u00f3 PDW / Submetralh.", "Nur PDWs / MPs");
            A("wset_4", "Shotguns Only", "Solo Escopetas", "S\u00f3 Espingardas", "Nur Schrotflinten");
            A("wset_5", "All (Class + PDW + Shotgun)", "Todas (Clase+PDW+Escop.)", "Todas (Classe+PDW+Esping.)", "Alle (Klasse+PDW+Schrot)");

            // Dynamic hints, diagnostics & status
            A("st_ready", "Ready.", "Listo.", "Pronto.", "Bereit.");
            A("hint_pts", "{0:0.#}x tickets", "{0:0.#}x puntos", "{0:0.#}x tickets", "{0:0.#}x Tickets");
            A("hint_nolim", "No limit", "Sin l\u00edmite", "Sem limite", "Unbegrenzt");
            A("hint_time", "{0}% time", "{0}% tiempo", "{0}% tempo", "{0}% Zeit");
            A("hint_faster", "{0:0.#}x faster", "{0:0.#}x m\u00e1s r\u00e1pido", "{0:0.#}x mais r\u00e1pido", "{0:0.#}x schneller");
            A("hint_norm", "Normal (100%)", "Normal (100%)", "Normal (100%)", "Normal (100%)");
            A("hint_slower", "Slower", "M\u00e1s lento", "Mais lento", "Langsamer");
            A("hint_inst", "Almost instant", "Casi instant\u00e1neo", "Quase instant\u00e2neo", "Fast sofort");
            A("hint_fast", "Fast ({0}%)", "R\u00e1pido ({0}%)", "R\u00e1pido ({0}%)", "Schnell ({0}%)");
            A("bots_rec", "PC rec.: {0} | Max: {1}", "Sugerido PC: {0} | M\u00e1x: {1}", "PC rec.: {0} | M\u00e1x: {1}", "PC Empf.: {0} | Max: {1}");
            A("on_word", "Enabled", "Activado", "Ativado", "Aktiv");
            A("off_word", "Disabled", "Desactivado", "Desativado", "Aus");
            A("sum_fmt", "Map: {0}  |  Mode: {1}\nTickets: {2}%  |  Veh. Respawn: {3}%  |  Player Respawn: {4}%\nRules: {5}  |  Bots: {6}  |  Bot Damage: {7:0.##}x\nVehicle Zoom: {8}  |  1-Shot Bolt Snipers: {9}/5\nAuto-close server when exiting VU: {10}",
                         "Mapa: {0}  |  Modo: {1}\nTickets: {2}%  |  Respawn Veh: {3}%  |  Respawn Jug: {4}%\nReglas: {5}  |  Bots: {6}  |  Da\u00f1o Bots: {7:0.##}x\nZoom veh\u00edculos: {8}  |  Francos cerrojo 1-tiro: {9}/5\nCierre autom\u00e1tico del server al salir de VU: {10}",
                         "Mapa: {0}  |  Modo: {1}\nTickets: {2}%  |  Respawn Ve\u00edc: {3}%  |  Respawn Jog: {4}%\nRegras: {5}  |  Bots: {6}  |  Dano Bots: {7:0.##}x\nZoom ve\u00edculos: {8}  |  Snipers ferrolho 1-tiro: {9}/5\nFechar server automaticamente ao sair do VU: {10}",
                         "Karte: {0}  |  Modus: {1}\nTickets: {2}%  |  Fahrz.-Resp: {3}%  |  Spieler-Resp: {4}%\nRegeln: {5}  |  Bots: {6}  |  Bot-Schaden: {7:0.##}x\nFahrzeug-Zoom: {8}  |  1-Schuss-Sniper: {9}/5\nServer automatisch mit VU beenden: {10}");

            A("diag_vu_ok", "[OK] Venice Unleashed (vu.exe) detected", "[OK] Venice Unleashed (vu.exe) detectado", "[OK] Venice Unleashed (vu.exe) detectado", "[OK] Venice Unleashed (vu.exe) erkannt");
            A("diag_vu_no", "[MISSING] Select vu.exe in Paths", "[FALTA] Seleccion\u00e1 vu.exe en Rutas", "[FALTA] Selecione vu.exe em Caminhos", "[FEHLT] vu.exe unter Pfade w\u00e4hlen");
            A("diag_key_ok", "[OK] server.key found in Server folder", "[OK] server.key presente en la carpeta del servidor", "[OK] server.key presente na pasta do servidor", "[OK] server.key im Server-Ordner gefunden");
            A("diag_key_no", "[WARN] server.key missing in Server folder", "[AVISO] Falta server.key en la carpeta del servidor", "[AVISO] Falta server.key na pasta do servidor", "[WARN] server.key fehlt im Server-Ordner");
            A("diag_fb_ok", "[OK] fun-bots mod detected", "[OK] Mod fun-bots detectado", "[OK] Mod fun-bots detectado", "[OK] fun-bots Mod erkannt");
            A("diag_fb_no", "[MISSING] fun-bots not found in Admin\\Mods\\fun-bots", "[FALTA] Mod fun-bots no encontrado en Admin\\Mods\\fun-bots", "[FALTA] fun-bots n\u00e3o encontrado em Admin\\Mods\\fun-bots", "[FEHLT] fun-bots fehlt in Admin\\Mods\\fun-bots");
            A("diag_ut_ok", "[OK] user-tweaks installed (Zoom + Player Damage)", "[OK] Mod user-tweaks instalado (Zoom + Da\u00f1o Jugador)", "[OK] Mod user-tweaks instalado (Zoom + Dano Jogador)", "[OK] user-tweaks installiert (Zoom + Spielerschaden)");
            A("diag_ut_no", "[AUTO] Will auto-install when you click Save", "[LISTO] Se instalar\u00e1 autom\u00e1ticamente al guardar", "[AUTO] Ser\u00e1 instalado automaticamente ao salvar", "[AUTO] Wird beim Speichern automatisch installiert");

            A("rcon_off", "Status: STOPPED (RCON port not responding)", "Estado: DETENIDO (puerto RCON sin respuesta)", "Status: PARADO (porta RCON sem resposta)", "Status: GESTOPPT (RCON-Port antwortet nicht)");
            A("rcon_map", "Map / Mode: {0}  ({1})", "Mapa / Modo: {0}  ({1})", "Mapa / Modo: {0}  ({1})", "Karte / Modus: {0}  ({1})");
            A("rcon_tix", "Tickets: Team 1: {0}  |  Team 2: {1}", "Tickets: Equipo 1: {0}  |  Equipo 2: {1}", "Tickets: Time 1: {0}  |  Time 2: {1}", "Tickets: Team 1: {0}  |  Team 2: {1}");
            A("rcon_pl", "Players: {0} / {1}  |  Server: {2}", "Jugadores: {0} / {1}  |  Server: {2}", "Jogadores: {0} / {1}  |  Server: {2}", "Spieler: {0} / {1}  |  Server: {2}");
            A("copied_cmd", "Copied to clipboard: {0}  (paste in VU ~ console)", "Copiado al portapapeles: {0}  (pegalo en consola ~ de VU)", "Copiado: {0}  (cole no console ~ do VU)", "Kopiert: {0}  (in VU-Konsole ~ einf\u00fcgen)");
            A("saved_ok", "Saved OK | {0} | Tickets {1}% | Respawn {2}%/{3}% | {4}", "Guardado OK | {0} | Tickets {1}% | Respawn {2}%/{3}% | {4}", "Salvo OK | {0} | Tickets {1}% | Respawn {2}%/{3}% | {4}", "Gespeichert | {0} | Tickets {1}% | Respawn {2}%/{3}% | {4}");
            A("saved_title", "Configuration saved", "Configuraci\u00f3n guardada", "Configura\u00e7\u00e3o salva", "Konfiguration gespeichert");
            A("saved_body", "Configuration saved successfully.\n\nMap: {0}\nTickets: {1}% | Veh/Player Respawn: {2}% / {3}%\nBots: {4} | Vehicle Zoom: {5}\n1-Shot Bolt Snipers: {6}/5\nF12 Cache status: {7}",
                            "Configuraci\u00f3n guardada correctamente.\n\nMapa: {0}\nTickets: {1}% | Respawn Veh/Jug: {2}% / {3}%\nBots: {4} | Zoom veh\u00edculos: {5}\nFrancos cerrojo 1-tiro: {6}/5\nEstado cach\u00e9 F12: {7}",
                            "Configura\u00e7\u00e3o salva com sucesso.\n\nMapa: {0}\nTickets: {1}% | Respawn Ve\u00edc/Jog: {2}% / {3}%\nBots: {4} | Zoom ve\u00edculos: {5}\nSnipers ferrolho 1-tiro: {6}/5\nStatus cache F12: {7}",
                            "Konfiguration erfolgreich gespeichert.\n\nKarte: {0}\nTickets: {1}% | Fahrz./Spieler-Respawn: {2}% / {3}%\nBots: {4} | Fahrzeug-Zoom: {5}\n1-Schuss-Sniper: {6}/5\nF12-Cache-Status: {7}");
            A("lang_changed", "Language switched to English (fun-bots: en_EN).", "Idioma cambiado a Espa\u00f1ol (fun-bots: es_ES).", "Idioma alterado para Portugu\u00eas (fun-bots: pt_PT).", "Sprache auf Deutsch ge\u00e4ndert (fun-bots: de_DE).");
            A("autoclose_msg", "VU Client closed - VU Server automatically stopped.", "Cliente VU cerrado - Servidor VU apagado autom\u00e1ticamente.", "Cliente VU fechado - Servidor VU parado automaticamente.", "VU Client beendet - VU Server automatisch gestoppt.");
        }
    }

    internal class KeyLabelItem
    {
        public string DisplayName { get; private set; }
        public string Key { get; private set; }

        public KeyLabelItem(string displayName, string key)
        {
            DisplayName = displayName;
            Key = key;
        }

        public override string ToString()
        {
            return DisplayName;
        }
    }

    internal class MapEntry
    {
        private string defaultName;
        public string DisplayName { get { return Loc.MapName(Code, defaultName); } }
        public string Code { get; private set; }
        public string PackName { get; private set; }
        public int PlayerSize { get; private set; }
        public string[] ValidModes { get; private set; }

        public MapEntry(string displayName, string code, string packName, int playerSize, string[] validModes)
        {
            defaultName = displayName;
            Code = code;
            PackName = packName;
            PlayerSize = playerSize;
            ValidModes = validModes;
        }

        public int RecommendedBots
        {
            get { return Math.Max(0, Math.Min(63, PlayerSize - 1)); }
        }

        public override string ToString()
        {
            return string.Format("[{0}] {1} - {2} ({3})", PlayerSize, DisplayName, PackName, Code);
        }
    }

    internal class DarkCardPanel : Panel
    {
        public Color BorderColor { get; set; }

        public DarkCardPanel()
        {
            BorderColor = Color.FromArgb(46, 56, 76);
            DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen pen = new Pen(BorderColor, 1f))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }
        }
    }

    internal class SidebarNavButton : Button
    {
        public bool IsActive { get; set; }
        public Color AccentColor { get; set; }
        public Color NormalBg { get; set; }
        public Color HoverBg { get; set; }
        public Color ActiveBg { get; set; }

        public SidebarNavButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            UseMnemonic = false;
            TextAlign = ContentAlignment.MiddleLeft;
            Padding = new Padding(18, 0, 8, 0);
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            AccentColor = Color.FromArgb(240, 120, 24);
            NormalBg = Color.FromArgb(13, 17, 24);
            HoverBg = Color.FromArgb(24, 30, 42);
            ActiveBg = Color.FromArgb(28, 35, 50);
        }

        public void SyncVisualState()
        {
            BackColor = IsActive ? ActiveBg : NormalBg;
            ForeColor = IsActive ? Color.White : Color.FromArgb(165, 178, 202);
            FlatAppearance.MouseOverBackColor = IsActive ? ActiveBg : HoverBg;
            FlatAppearance.MouseDownBackColor = ActiveBg;
            Font = new Font("Segoe UI", 9.5f, IsActive ? FontStyle.Bold : FontStyle.Regular);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            base.OnPaint(pevent);
            if (IsActive)
            {
                using (SolidBrush b = new SolidBrush(AccentColor))
                {
                    pevent.Graphics.FillRectangle(b, 0, 4, 4, Height - 8);
                }
            }
        }
    }

    internal class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel()
        {
            DoubleBuffered = true;
        }
    }

    internal class MainForm : Form
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        private static readonly Color BgWindow = Color.FromArgb(20, 24, 33);
        private static readonly Color BgSidebar = Color.FromArgb(13, 17, 24);
        private static readonly Color BgHeader = Color.FromArgb(16, 20, 29);
        private static readonly Color BgDock = Color.FromArgb(14, 18, 26);
        private static readonly Color BgCard = Color.FromArgb(26, 32, 45);
        private static readonly Color BgInput = Color.FromArgb(35, 43, 60);
        private static readonly Color BorderSubtle = Color.FromArgb(46, 57, 78);
        private static readonly Color TextPrimary = Color.FromArgb(238, 241, 246);
        private static readonly Color TextMuted = Color.FromArgb(144, 158, 182);
        private static readonly Color AccentOrange = Color.FromArgb(240, 120, 24);
        private static readonly Color AccentOrangeHover = Color.FromArgb(255, 142, 48);
        private static readonly Color AccentBlue = Color.FromArgb(48, 144, 255);
        private static readonly Color AccentCyan = Color.FromArgb(56, 198, 224);
        private static readonly Color ColorVeryEasy = Color.FromArgb(26, 168, 190);
        private static readonly Color ColorEasy = Color.FromArgb(46, 168, 74);
        private static readonly Color ColorMedium = Color.FromArgb(224, 136, 44);
        private static readonly Color ColorHard = Color.FromArgb(222, 68, 72);
        private static readonly Color BtnNeutral = Color.FromArgb(38, 47, 66);
        private static readonly Color BtnNeutralHover = Color.FromArgb(52, 63, 86);

        private List<MapEntry> allMaps;
        private Dictionary<Control, string> locControls;
        private VuServerStatus lastPolledStatus;

        // Navegacion
        private SidebarNavButton[] navButtons;
        private Panel[] pages;
        private int activePageIndex;
        private Label lblPageTitle;
        private Label lblPageSub;
        private ComboBox cmbQuickProfile;
        private ComboBox cmbLanguage;
        private Label lblServerPill;
        private Button btnCopyConnectTop;

        // Sidebar hardware/diagnostico
        private Label lblSideCpu;
        private Label lblSideFunBots;
        private Label lblSideTweaks;
        private Label lblSideKey;
        private Button btnSideCopyConnect;

        // Pagina 0: Partida y Mapa
        private Button btnSizeAll;
        private Button btnSize64;
        private Button btnSize32;
        private Button btnSize16;
        private ComboBox cmbMap;
        private ComboBox cmbMode;
        private TextBox txtServerName;
        private NumericUpDown numTickets;
        private Label lblTicketsHint;
        private NumericUpDown numRoundTime;
        private Label lblTimeHint;
        private NumericUpDown numVehicleRespawn;
        private Label lblVehRespawnHint;
        private NumericUpDown numPlayerRespawn;
        private Label lblPlRespawnHint;
        private CheckBox chkVehicleZoom;
        private NumericUpDown numVehicleZoom;
        private CheckBox chkRegenHealth;
        private CheckBox chkKillCam;
        private CheckBox chkMiniMap;
        private CheckBox chkFriendlyFire;
        private CheckBox chkAllowVehicles;
        private CheckBox chkUnlockAll;
        private Label lblSessionSummary;

        // Pagina 1: Bots e IA
        private Label lblBotsRecommended;
        private TrackBar tbBots;
        private NumericUpDown numBots;
        private CheckBox chkSpawnBothTeams;
        private CheckBox chkAimForHead;
        private CheckBox chkIgnorePermissions;
        private CheckBox chkUseVehicles;
        private CheckBox chkUseAirVehicles;
        private CheckBox chkUseJets;
        private ComboBox cmbBotKit;
        private ComboBox cmbBotWeapon;
        private ComboBox cmbBotWeaponSet;
        private CheckBox chkBotsRevive;
        private CheckBox chkBotsGrenades;
        private CheckBox chkBotsDeploy;
        private Button btnVeryEasy;
        private Button btnEasy;
        private Button btnMedium;
        private Button btnHard;
        private Label lblAim;
        private Label lblSniperAim;
        private NumericUpDown numAim;
        private NumericUpDown numSniperAim;
        private NumericUpDown numFirstShotDelay;
        private NumericUpDown numReaction;
        private NumericUpDown numRecoil;
        private NumericUpDown numDamage;

        // Pagina 2: Armas y Dano
        private CheckBox chkBoltOneShot;
        private CheckBox chkSV98;
        private CheckBox chkM40A5;
        private CheckBox chkM98B;
        private CheckBox chkL96;
        private CheckBox chkJNG90;
        private NumericUpDown numPlAssault;
        private NumericUpDown numPlCarbine;
        private NumericUpDown numPlLMG;
        private NumericUpDown numPlPDW;
        private NumericUpDown numPlBoltSniper;
        private NumericUpDown numPlSemiSniper;
        private NumericUpDown numPlShotgun;
        private NumericUpDown numPlPistol;
        private NumericUpDown numPlKnife;
        private NumericUpDown numPlVehicles;
        private NumericUpDown numGlobalBullet;
        private NumericUpDown numBotAssault;
        private NumericUpDown numBotCarabine;
        private NumericUpDown numBotLMG;
        private NumericUpDown numBotPDW;
        private NumericUpDown numBotSniper;
        private NumericUpDown numBotShotgun;
        private NumericUpDown numBotPistol;
        private NumericUpDown numBotKnife;
        private NumericUpDown numBotVehicles;

        // Pagina 3: Control en Vivo (RCON)
        private Label lblRconState;
        private Label lblRconMapMode;
        private Label lblRconTickets;
        private Label lblRconPlayers;
        private CheckBox chkRconAutoRefresh;
        private TextBox txtRconChat;
        private TextBox txtRconLog;
        private TextBox txtRconCmd;

        // Pagina 4: Perfiles
        private ListBox lstProfiles;
        private TextBox txtProfileName;

        // Pagina 5: Rutas y Sistema
        private TextBox txtServerFolder;
        private TextBox txtServerPath;
        private TextBox txtVuPath;
        private NumericUpDown numGamePort;
        private NumericUpDown numRconPort;
        private TextBox txtRconPassword;
        private Label lblDataDirInfo;
        private CheckBox chkAntiLag;
        private CheckBox chkLaunchVu;
        private NumericUpDown numVuDelay;
        private CheckBox chkAutoCloseServer;
        private Label lblDiagVu;
        private Label lblDiagKey;
        private Label lblDiagFunBots;
        private Label lblDiagUserTweaks;

        // Dock inferior
        private Label lblStatus;
        private Button btnStopServer;
        private Button btnSave;
        private Button btnLaunch;

        // Estado runtime
        private Process launchedServerProcess;
        private System.Windows.Forms.Timer vuLaunchTimer;
        private System.Windows.Forms.Timer liveMonitorTimer;
        private int waitElapsedSeconds;
        private int waitMaxSeconds;
        private int readySettleSeconds;
        private int lastServerReadyState;
        private int isProbingServer;
        private int isPollingMonitor;
        private string pendingVuPath;
        private bool vuClientWatcherArmed;
        private bool vuClientWasSeenRunning;
        private bool isUpdatingControls;
        private bool useLegacyAimKeys;

        private string ServerFolderPath { get { return txtServerFolder != null ? txtServerFolder.Text.Trim() : ""; } }
        private string MapListPath { get { return Path.Combine(ServerFolderPath, @"Admin\MapList.txt"); } }
        private string ModListPath { get { return Path.Combine(ServerFolderPath, @"Admin\ModList.txt"); } }
        private string StartupPath { get { return Path.Combine(ServerFolderPath, @"Admin\Startup.txt"); } }
        private string BotConfigPath { get { return Path.Combine(ServerFolderPath, @"Admin\Mods\fun-bots\ext\Shared\Config.lua"); } }
        private string BotDbPath { get { return Path.Combine(ServerFolderPath, @"Admin\Mods\fun-bots\mod.db"); } }
        private string UserTweaksConfigPath { get { return Path.Combine(ServerFolderPath, @"Admin\Mods\user-tweaks\ext\Shared\Config.lua"); } }

        public MainForm()
        {
            locControls = new Dictionary<Control, string>();
            lastPolledStatus = new VuServerStatus();
            Loc.CurrentLang = Loc.DetectSystemLang();

            InitializeCatalogs();
            InitializeWindow();
            BuildShell();
            BuildPage0Match();
            BuildPage1Bots();
            BuildPage2Weapons();
            BuildPage3LiveRcon();
            BuildPage4Profiles();
            BuildPage5System();
            ApplySizeFilter(0, false);
            LoadPortableAppConfig();
            ApplyLocalization();
            SelectPage(0);
            LoadAllServerSettings();
            RefreshProfilesList();
            RefreshDiagnostics();
            UpdateSessionSummary();
            UpdateLaunchButtonText();
        }

        private T BindLoc<T>(T ctrl, string key) where T : Control
        {
            Label lbl = ctrl as Label;
            if (lbl != null) lbl.UseMnemonic = false;
            ButtonBase bb = ctrl as ButtonBase;
            if (bb != null) bb.UseMnemonic = false;
            locControls[ctrl] = key;
            ctrl.Text = Loc.T(key);
            return ctrl;
        }

        private void ApplyLocalization()
        {
            Text = Loc.T("win_title");
            foreach (KeyValuePair<Control, string> kv in locControls)
            {
                kv.Key.Text = Loc.T(kv.Value);
            }

            if (navButtons != null)
            {
                for (int i = 0; i < navButtons.Length; i++)
                {
                    navButtons[i].Text = Loc.T("nav_" + i);
                }
            }

            if (lblSideCpu != null)
            {
                lblSideCpu.Text = Loc.TF("side_cpu", Environment.ProcessorCount);
            }

            if (lblDataDirInfo != null)
            {
                lblDataDirInfo.Text = "Portable data: " + PortableStorage.GetDataDirectory();
            }

            isUpdatingControls = true;
            try
            {
                RebuildLocalizedBotCombos();
                KeyLabelItem prevMode = cmbMode.SelectedItem as KeyLabelItem;
                RefreshModesForSelectedMap(prevMode != null ? prevMode.Key : null);
                cmbMap.Invalidate();

                if (cmbQuickProfile != null && cmbQuickProfile.Items.Count > 0)
                {
                    int prevIdx = cmbQuickProfile.SelectedIndex;
                    cmbQuickProfile.Items[0] = Loc.T("prof_custom");
                    cmbQuickProfile.SelectedIndex = prevIdx >= 0 ? prevIdx : 0;
                }
            }
            finally
            {
                isUpdatingControls = false;
            }

            UpdateAimKeyLabels();
            SelectPage(activePageIndex);
            UpdateHintsAndSummary();
            RefreshDiagnostics();
            ApplyLiveStatusToUi(lastPolledStatus, false);
            UpdateLaunchButtonText();
        }

        private void RebuildLocalizedBotCombos()
        {
            string prevKit = (cmbBotKit.SelectedItem as KeyLabelItem) != null ? ((KeyLabelItem)cmbBotKit.SelectedItem).Key : "BotKits.RANDOM_KIT";
            string prevWeap = (cmbBotWeapon.SelectedItem as KeyLabelItem) != null ? ((KeyLabelItem)cmbBotWeapon.SelectedItem).Key : "BotWeapons.Auto";
            string prevSet = (cmbBotWeaponSet.SelectedItem as KeyLabelItem) != null ? ((KeyLabelItem)cmbBotWeaponSet.SelectedItem).Key : "WeaponSets.Custom";

            cmbBotKit.Items.Clear();
            cmbBotKit.Items.Add(new KeyLabelItem(Loc.T("kit_0"), "BotKits.RANDOM_KIT"));
            cmbBotKit.Items.Add(new KeyLabelItem(Loc.T("kit_1"), "BotKits.Assault"));
            cmbBotKit.Items.Add(new KeyLabelItem(Loc.T("kit_2"), "BotKits.Engineer"));
            cmbBotKit.Items.Add(new KeyLabelItem(Loc.T("kit_3"), "BotKits.Support"));
            cmbBotKit.Items.Add(new KeyLabelItem(Loc.T("kit_4"), "BotKits.Recon"));
            SelectComboKey(cmbBotKit, prevKit);
            if (cmbBotKit.SelectedIndex < 0) cmbBotKit.SelectedIndex = 0;

            cmbBotWeapon.Items.Clear();
            cmbBotWeapon.Items.Add(new KeyLabelItem(Loc.T("weap_0"), "BotWeapons.Auto"));
            cmbBotWeapon.Items.Add(new KeyLabelItem(Loc.T("weap_1"), "BotWeapons.Primary"));
            cmbBotWeapon.Items.Add(new KeyLabelItem(Loc.T("weap_2"), "BotWeapons.Pistol"));
            cmbBotWeapon.Items.Add(new KeyLabelItem(Loc.T("weap_3"), "BotWeapons.Knife"));
            cmbBotWeapon.Items.Add(new KeyLabelItem(Loc.T("weap_4"), "BotWeapons.Grenade"));
            SelectComboKey(cmbBotWeapon, prevWeap);
            if (cmbBotWeapon.SelectedIndex < 0) cmbBotWeapon.SelectedIndex = 0;

            cmbBotWeaponSet.Items.Clear();
            cmbBotWeaponSet.Items.Add(new KeyLabelItem(Loc.T("wset_0"), "WeaponSets.Custom"));
            cmbBotWeaponSet.Items.Add(new KeyLabelItem(Loc.T("wset_1"), "WeaponSets.Class"));
            cmbBotWeaponSet.Items.Add(new KeyLabelItem(Loc.T("wset_2"), "WeaponSets.Class_PDW"));
            cmbBotWeaponSet.Items.Add(new KeyLabelItem(Loc.T("wset_3"), "WeaponSets.PDW"));
            cmbBotWeaponSet.Items.Add(new KeyLabelItem(Loc.T("wset_4"), "WeaponSets.Shotgun"));
            cmbBotWeaponSet.Items.Add(new KeyLabelItem(Loc.T("wset_5"), "WeaponSets.Class_PDW_Shotgun"));
            SelectComboKey(cmbBotWeaponSet, prevSet);
            if (cmbBotWeaponSet.SelectedIndex < 0) cmbBotWeaponSet.SelectedIndex = 0;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeWin32.TryEnableDarkTitleBar(Handle);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            ClampToWorkingArea();
            liveMonitorTimer.Start();
            TriggerLiveStatusPoll(false);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            SavePortableAppConfig();
            if (vuLaunchTimer != null)
            {
                vuLaunchTimer.Stop();
                vuLaunchTimer.Dispose();
                vuLaunchTimer = null;
            }
            if (liveMonitorTimer != null)
            {
                liveMonitorTimer.Stop();
                liveMonitorTimer.Dispose();
                liveMonitorTimer = null;
            }
            base.OnFormClosing(e);
        }

        private void ClampToWorkingArea()
        {
            try
            {
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                if (Width > wa.Width || Height > wa.Height)
                {
                    FormBorderStyle = FormBorderStyle.Sizable;
                    MaximizeBox = true;
                    Width = Math.Min(Width, wa.Width);
                    Height = Math.Min(Height, wa.Height);
                    Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);
                }
            }
            catch
            {
            }
        }

        private void InitializeCatalogs()
        {
            string[] baseModes = new string[] { "ConquestLarge0", "ConquestSmall0", "RushLarge0", "TeamDeathMatch0" };
            string[] b2kAssaultModes = new string[] { "ConquestAssaultLarge0", "ConquestAssaultSmall0", "RushLarge0", "TeamDeathMatch0" };
            string[] b2kOmanModes = new string[] { "ConquestLarge0", "ConquestSmall0", "ConquestAssaultSmall0", "RushLarge0", "TeamDeathMatch0" };
            string[] cqModes = new string[] { "Domination0", "TeamDeathMatchC0", "GunMaster0", "SquadDeathMatch0" };
            string[] akModes = new string[] { "ConquestLarge0", "ConquestSmall0", "RushLarge0", "TankSuperiority0", "TeamDeathMatch0" };
            string[] amModes = new string[] { "ConquestLarge0", "ConquestSmall0", "RushLarge0", "Scavenger0", "TeamDeathMatch0", "GunMaster0" };
            string[] amRubbleModes = new string[] { "ConquestAssaultLarge0", "ConquestAssaultSmall0", "RushLarge0", "Scavenger0", "TeamDeathMatch0", "GunMaster0" };
            string[] egModes = new string[] { "ConquestLarge0", "ConquestSmall0", "RushLarge0", "AirSuperiority0", "TeamDeathMatch0" };
            string[] egKiasarModes = new string[] { "ConquestLarge0", "ConquestSmall0", "RushLarge0", "CaptureTheFlag0", "AirSuperiority0", "TeamDeathMatch0" };

            allMaps = new List<MapEntry>();

            // 64 JUGADORES (15 mapas)
            allMaps.Add(new MapEntry("Desierto de Bandar", "XP3_Desert", "Armored Kill", 64, akModes));
            allMaps.Add(new MapEntry("Monta\u00f1as Alborz", "XP3_Alborz", "Armored Kill", 64, akModes));
            allMaps.Add(new MapEntry("Escudo Blindado", "XP3_Shield", "Armored Kill", 64, akModes));
            allMaps.Add(new MapEntry("Valle de la Muerte", "XP3_Valley", "Armored Kill", 64, akModes));
            allMaps.Add(new MapEntry("Frontera del Caspio", "MP_007", "Base", 64, baseModes));
            allMaps.Add(new MapEntry("Operaci\u00f3n Firestorm", "MP_012", "Base", 64, baseModes));
            allMaps.Add(new MapEntry("Isla de Kharg", "MP_018", "Base", 64, baseModes));
            allMaps.Add(new MapEntry("Golfo de Om\u00e1n", "XP1_002", "Back to Karkand", 64, b2kOmanModes));
            allMaps.Add(new MapEntry("Isla Wake", "XP1_004", "Back to Karkand", 64, b2kAssaultModes));
            allMaps.Add(new MapEntry("Ataque a Karkand", "XP1_001", "Back to Karkand", 64, b2kAssaultModes));
            allMaps.Add(new MapEntry("Pen\u00ednsula de Sharqi", "XP1_003", "Back to Karkand", 64, b2kAssaultModes));
            allMaps.Add(new MapEntry("Operaci\u00f3n Ribera", "XP5_001", "End Game", 64, egModes));
            allMaps.Add(new MapEntry("Llanuras de Nebandan", "XP5_002", "End Game", 64, egModes));
            allMaps.Add(new MapEntry("Ferrocarril de Kiasar", "XP5_003", "End Game", 64, egKiasarModes));
            allMaps.Add(new MapEntry("Oleoducto de Sabalan", "XP5_004", "End Game", 64, egModes));

            // 32 JUGADORES (10 mapas)
            allMaps.Add(new MapEntry("Operaci\u00f3n Metro", "MP_Subway", "Base", 32, baseModes));
            allMaps.Add(new MapEntry("Gran Bazar", "MP_001", "Base", 32, baseModes));
            allMaps.Add(new MapEntry("Cruce del Sena", "MP_011", "Base", 32, baseModes));
            allMaps.Add(new MapEntry("Autopista de Teher\u00e1n", "MP_003", "Base", 32, baseModes));
            allMaps.Add(new MapEntry("Picos de Damavand", "MP_013", "Base", 32, baseModes));
            allMaps.Add(new MapEntry("Canales de Noshahr", "MP_017", "Base", 32, baseModes));
            allMaps.Add(new MapEntry("Monolito de Markaz", "XP4_FD", "Aftermath", 32, amModes));
            allMaps.Add(new MapEntry("Palacio de Azadi", "XP4_Parl", "Aftermath", 32, amModes));
            allMaps.Add(new MapEntry("Epicentro", "XP4_Quake", "Aftermath", 32, amModes));
            allMaps.Add(new MapEntry("Mercado de Talah", "XP4_Rubble", "Aftermath", 32, amRubbleModes));

            // 16 JUGADORES (4 mapas)
            allMaps.Add(new MapEntry("Torre Ziba", "XP2_Skybar", "Close Quarters", 16, cqModes));
            allMaps.Add(new MapEntry("Metal Desechado", "XP2_Factory", "Close Quarters", 16, cqModes));
            allMaps.Add(new MapEntry("Operaci\u00f3n 925", "XP2_Office", "Close Quarters", 16, cqModes));
            allMaps.Add(new MapEntry("Fortaleza de Donya", "XP2_Palace", "Close Quarters", 16, cqModes));
        }

        private void InitializeWindow()
        {
            Text = "BF3 VU Server Studio v2.1 - Universal Launcher";
            ClientSize = new Size(1060, 614);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = BgWindow;
            ForeColor = TextPrimary;
            Font = new Font("Segoe UI", 9f, FontStyle.Regular);
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;

            try
            {
                Icon exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null) Icon = exeIcon;
            }
            catch
            {
            }

            vuLaunchTimer = new System.Windows.Forms.Timer();
            vuLaunchTimer.Interval = 1000;
            vuLaunchTimer.Tick += VuLaunchTimer_Tick;

            liveMonitorTimer = new System.Windows.Forms.Timer();
            liveMonitorTimer.Interval = 3500;
            liveMonitorTimer.Tick += LiveMonitorTimer_Tick;
        }

        private void BuildShell()
        {
            // ===== SIDEBAR IZQUIERDO (204 x 614) =====
            DoubleBufferedPanel sidebar = new DoubleBufferedPanel();
            sidebar.Location = new Point(0, 0);
            sidebar.Size = new Size(204, 614);
            sidebar.BackColor = BgSidebar;
            sidebar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (SolidBrush topAccent = new SolidBrush(AccentOrange))
                {
                    e.Graphics.FillRectangle(topAccent, 0, 0, sidebar.Width, 3);
                }
                using (Pen p = new Pen(BorderSubtle, 1f))
                {
                    e.Graphics.DrawLine(p, sidebar.Width - 1, 0, sidebar.Width - 1, sidebar.Height);
                }
            };

            Label lblBrand = new Label();
            lblBrand.Text = "BF3 // VU";
            lblBrand.Font = new Font("Segoe UI", 14.5f, FontStyle.Bold);
            lblBrand.ForeColor = TextPrimary;
            lblBrand.Location = new Point(18, 12);
            lblBrand.Size = new Size(170, 26);
            sidebar.Controls.Add(lblBrand);

            Label lblBrandSub = new Label();
            lblBrandSub.Text = "SERVER STUDIO  v2.1";
            lblBrandSub.Font = new Font("Segoe UI", 7.75f, FontStyle.Bold);
            lblBrandSub.ForeColor = AccentOrange;
            lblBrandSub.Location = new Point(20, 39);
            lblBrandSub.Size = new Size(168, 16);
            sidebar.Controls.Add(lblBrandSub);

            Panel sideSep = new Panel();
            sideSep.Location = new Point(16, 66);
            sideSep.Size = new Size(172, 1);
            sideSep.BackColor = BorderSubtle;
            sidebar.Controls.Add(sideSep);

            navButtons = new SidebarNavButton[6];
            for (int i = 0; i < 6; i++)
            {
                int pageIdx = i;
                SidebarNavButton nb = new SidebarNavButton();
                nb.Text = Loc.T("nav_" + i);
                nb.Location = new Point(0, 76 + i * 47);
                nb.Size = new Size(203, 43);
                nb.Click += delegate(object s, EventArgs e) { SelectPage(pageIdx); };
                navButtons[i] = nb;
                sidebar.Controls.Add(nb);
            }

            // Selector de idioma (4 idiomas globales: EN / ES / PT / DE)
            sidebar.Controls.Add(BindLoc(CreateFieldLabel("Language / Idioma:", 14, 368, 176), "lbl_lang"));
            cmbLanguage = CreateDarkComboBox(14, 387, 176);
            cmbLanguage.Items.Add(new KeyLabelItem("English (EN)", "en"));
            cmbLanguage.Items.Add(new KeyLabelItem("Espa\u00f1ol (ES)", "es"));
            cmbLanguage.Items.Add(new KeyLabelItem("Portugu\u00eas (PT)", "pt"));
            cmbLanguage.Items.Add(new KeyLabelItem("Deutsch (DE)", "de"));
            cmbLanguage.SelectedIndexChanged += CmbLanguage_SelectedIndexChanged;
            sidebar.Controls.Add(cmbLanguage);

            // Tarjeta de estado rapido en el sidebar
            DarkCardPanel sideInfo = CreateCard(12, 428, 180, 174);
            sideInfo.BackColor = Color.FromArgb(19, 24, 34);
            sideInfo.Controls.Add(BindLoc(CreateSectionTitle("SISTEMA Y CONEXI\u00d3N", 10, 9, 160), "side_sys"));

            lblSideCpu = CreateFieldLabel(Loc.TF("side_cpu", Environment.ProcessorCount), 10, 30, 160);
            lblSideCpu.ForeColor = AccentCyan;
            sideInfo.Controls.Add(lblSideCpu);

            lblSideFunBots = CreateFieldLabel("fun-bots: ...", 10, 50, 160);
            sideInfo.Controls.Add(lblSideFunBots);

            lblSideTweaks = CreateFieldLabel("user-tweaks: ...", 10, 70, 160);
            sideInfo.Controls.Add(lblSideTweaks);

            lblSideKey = CreateFieldLabel("server.key: ...", 10, 90, 160);
            sideInfo.Controls.Add(lblSideKey);

            Label lblLocalTip = BindLoc(CreateFieldLabel("Consola (~): ping ~1ms", 10, 113, 160), "side_tip");
            lblLocalTip.Font = new Font("Segoe UI", 7.5f, FontStyle.Italic);
            sideInfo.Controls.Add(lblLocalTip);

            btnSideCopyConnect = BindLoc(CreateFlatButton("Copiar connect local", 10, 134, 160, 28, BtnNeutral, BtnNeutralHover, AccentBlue, TextPrimary), "btn_copy_local");
            btnSideCopyConnect.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            btnSideCopyConnect.Click += delegate(object s, EventArgs e) { CopyLocalConnectCommand(); };
            sideInfo.Controls.Add(btnSideCopyConnect);

            sidebar.Controls.Add(sideInfo);
            Controls.Add(sidebar);

            // ===== HEADER SUPERIOR (X=204, W=856, H=54) =====
            DoubleBufferedPanel header = new DoubleBufferedPanel();
            header.Location = new Point(204, 0);
            header.Size = new Size(856, 54);
            header.BackColor = BgHeader;
            header.Paint += delegate(object s, PaintEventArgs e)
            {
                using (SolidBrush topAccent = new SolidBrush(AccentOrange))
                {
                    e.Graphics.FillRectangle(topAccent, 0, 0, header.Width, 3);
                }
                using (Pen p = new Pen(BorderSubtle, 1f))
                {
                    e.Graphics.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1);
                }
            };

            lblPageTitle = new Label();
            lblPageTitle.UseMnemonic = false;
            lblPageTitle.Text = Loc.T("title_0");
            lblPageTitle.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
            lblPageTitle.ForeColor = TextPrimary;
            lblPageTitle.Location = new Point(18, 7);
            lblPageTitle.Size = new Size(388, 22);
            header.Controls.Add(lblPageTitle);

            lblPageSub = new Label();
            lblPageSub.UseMnemonic = false;
            lblPageSub.Text = Loc.T("sub_0");
            lblPageSub.Font = new Font("Segoe UI", 8f, FontStyle.Regular);
            lblPageSub.ForeColor = TextMuted;
            lblPageSub.Location = new Point(18, 30);
            lblPageSub.Size = new Size(392, 16);
            header.Controls.Add(lblPageSub);

            header.Controls.Add(BindLoc(CreateFieldLabel("Perfil:", 414, 18, 42), "lbl_profile_top"));
            cmbQuickProfile = CreateDarkComboBox(458, 14, 144);
            cmbQuickProfile.SelectedIndexChanged += CmbQuickProfile_SelectedIndexChanged;
            header.Controls.Add(cmbQuickProfile);

            lblServerPill = new Label();
            lblServerPill.Text = Loc.T("pill_off");
            lblServerPill.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            lblServerPill.ForeColor = TextMuted;
            lblServerPill.BackColor = BgInput;
            lblServerPill.TextAlign = ContentAlignment.MiddleCenter;
            lblServerPill.Location = new Point(612, 14);
            lblServerPill.Size = new Size(140, 26);
            lblServerPill.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(BorderSubtle, 1f))
                {
                    e.Graphics.DrawRectangle(p, 0, 0, lblServerPill.Width - 1, lblServerPill.Height - 1);
                }
            };
            header.Controls.Add(lblServerPill);

            btnCopyConnectTop = BindLoc(CreateFlatButton("Copiar IP", 760, 14, 80, 26, BtnNeutral, BtnNeutralHover, BorderSubtle, TextPrimary), "btn_copy_ip");
            btnCopyConnectTop.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            btnCopyConnectTop.Click += delegate(object s, EventArgs e) { CopyLocalConnectCommand(); };
            header.Controls.Add(btnCopyConnectTop);

            Controls.Add(header);

            // ===== AREA DE CONTENIDO (6 paginas, X=204, Y=54, W=856, H=496) =====
            pages = new Panel[6];
            for (int i = 0; i < pages.Length; i++)
            {
                DoubleBufferedPanel pg = new DoubleBufferedPanel();
                pg.Location = new Point(204, 54);
                pg.Size = new Size(856, 496);
                pg.BackColor = BgWindow;
                pg.AutoScroll = true;
                pg.Visible = false;
                pages[i] = pg;
                Controls.Add(pg);
            }

            // ===== DOCK INFERIOR PERSISTENTE (X=204, Y=550, W=856, H=64) =====
            DoubleBufferedPanel dock = new DoubleBufferedPanel();
            dock.Location = new Point(204, 550);
            dock.Size = new Size(856, 64);
            dock.BackColor = BgDock;
            dock.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(BorderSubtle, 1f))
                {
                    e.Graphics.DrawLine(p, 0, 0, dock.Width, 0);
                }
            };

            lblStatus = new Label();
            lblStatus.Location = new Point(18, 12);
            lblStatus.Size = new Size(376, 40);
            lblStatus.Font = new Font("Segoe UI", 8.25f, FontStyle.Regular);
            lblStatus.ForeColor = TextMuted;
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            lblStatus.Text = Loc.T("st_ready");
            dock.Controls.Add(lblStatus);

            btnStopServer = BindLoc(CreateFlatButton("Detener Server", 402, 13, 114, 38, BtnNeutral, BtnNeutralHover, ColorHard, TextPrimary), "btn_stop");
            btnStopServer.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnStopServer.Click += BtnStopServer_Click;
            dock.Controls.Add(btnStopServer);

            btnSave = BindLoc(CreateFlatButton("Guardar Config", 524, 13, 128, 38, BtnNeutral, BtnNeutralHover, AccentBlue, TextPrimary), "btn_save");
            btnSave.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnSave.Click += BtnSave_Click;
            dock.Controls.Add(btnSave);

            btnLaunch = CreateFlatButton(Loc.T("btn_launch_both"), 660, 11, 180, 42, AccentOrange, AccentOrangeHover, AccentOrange, Color.White);
            btnLaunch.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            btnLaunch.Click += BtnLaunch_Click;
            dock.Controls.Add(btnLaunch);

            Controls.Add(dock);
        }

        private void CmbLanguage_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (isUpdatingControls) return;
            KeyLabelItem item = cmbLanguage.SelectedItem as KeyLabelItem;
            if (item == null) return;
            Loc.CurrentLang = item.Key;
            ApplyLocalization();
            SavePortableAppConfig();
            SetStatus(Loc.T("lang_changed"), AccentCyan);
        }

        private void SelectPage(int index)
        {
            activePageIndex = index;
            for (int i = 0; i < pages.Length; i++)
            {
                pages[i].Visible = (i == index);
                navButtons[i].IsActive = (i == index);
                navButtons[i].SyncVisualState();
            }

            lblPageTitle.Text = Loc.T("title_" + index);
            lblPageSub.Text = Loc.T("sub_" + index);

            if (index == 0) UpdateSessionSummary();
            else if (index == 3) TriggerLiveStatusPoll(true);
            else if (index == 5) RefreshDiagnostics();
        }

        private void BuildPage0Match()
        {
            Panel page = pages[0];

            DarkCardPanel cardMap = CreateCard(16, 14, 406, 242);
            cardMap.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 378), "p0_c1"));

            btnSizeAll = BindLoc(CreateFilterButton("", 14, 32, 90, 26, AccentOrange), "f_all");
            btnSizeAll.Click += delegate(object s, EventArgs e) { ApplySizeFilter(0, false); };
            cardMap.Controls.Add(btnSizeAll);

            btnSize64 = BindLoc(CreateFilterButton("", 110, 32, 90, 26, AccentOrange), "f_64");
            btnSize64.Click += delegate(object s, EventArgs e) { ApplySizeFilter(64, true); };
            cardMap.Controls.Add(btnSize64);

            btnSize32 = BindLoc(CreateFilterButton("", 206, 32, 90, 26, AccentBlue), "f_32");
            btnSize32.Click += delegate(object s, EventArgs e) { ApplySizeFilter(32, true); };
            cardMap.Controls.Add(btnSize32);

            btnSize16 = BindLoc(CreateFilterButton("", 302, 32, 90, 26, ColorEasy), "f_16");
            btnSize16.Click += delegate(object s, EventArgs e) { ApplySizeFilter(16, true); };
            cardMap.Controls.Add(btnSize16);

            cardMap.Controls.Add(BindLoc(CreateFieldLabel("", 14, 66, 378), "p0_map"));
            cmbMap = CreateDarkComboBox(14, 84, 378);
            cmbMap.MaxDropDownItems = 14;
            cmbMap.SelectedIndexChanged += CmbMap_SelectedIndexChanged;
            cardMap.Controls.Add(cmbMap);

            cardMap.Controls.Add(BindLoc(CreateFieldLabel("", 14, 118, 184), "p0_mode"));
            cmbMode = CreateDarkComboBox(14, 136, 184);
            cmbMode.SelectedIndexChanged += delegate(object s, EventArgs e) { UpdateSessionSummary(); };
            cardMap.Controls.Add(cmbMode);

            cardMap.Controls.Add(BindLoc(CreateFieldLabel("", 208, 118, 184), "p0_srvname"));
            txtServerName = CreateDarkTextBox(208, 136, 184, false);
            cardMap.Controls.Add(txtServerName);

            cardMap.Controls.Add(BindLoc(CreateFieldLabel("", 14, 172, 184), "p0_tickets"));
            numTickets = CreateDarkNumeric(14, 190, 74, 50, 1000, 0, 50m);
            numTickets.Value = 250;
            numTickets.ValueChanged += delegate(object s, EventArgs e) { UpdateHintsAndSummary(); };
            cardMap.Controls.Add(numTickets);

            lblTicketsHint = CreateFieldLabel("", 94, 193, 104);
            lblTicketsHint.ForeColor = AccentOrange;
            cardMap.Controls.Add(lblTicketsHint);

            cardMap.Controls.Add(BindLoc(CreateFieldLabel("", 208, 172, 184), "p0_time"));
            numRoundTime = CreateDarkNumeric(208, 190, 74, 0, 500, 0, 50m);
            numRoundTime.Value = 0;
            numRoundTime.ValueChanged += delegate(object s, EventArgs e) { UpdateHintsAndSummary(); };
            cardMap.Controls.Add(numRoundTime);

            lblTimeHint = CreateFieldLabel("", 288, 193, 104);
            cardMap.Controls.Add(lblTimeHint);

            page.Controls.Add(cardMap);

            DarkCardPanel cardRespawn = CreateCard(16, 268, 406, 214);
            cardRespawn.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 378), "p0_c2"));

            cardRespawn.Controls.Add(BindLoc(CreateFieldLabel("", 14, 34, 184), "p0_veh_resp"));
            numVehicleRespawn = CreateDarkNumeric(14, 52, 74, 10, 300, 0, 10m);
            numVehicleRespawn.Value = 50;
            numVehicleRespawn.ValueChanged += delegate(object s, EventArgs e) { UpdateHintsAndSummary(); };
            cardRespawn.Controls.Add(numVehicleRespawn);

            lblVehRespawnHint = CreateFieldLabel("", 94, 55, 104);
            lblVehRespawnHint.ForeColor = AccentCyan;
            cardRespawn.Controls.Add(lblVehRespawnHint);

            cardRespawn.Controls.Add(BindLoc(CreateFieldLabel("", 208, 34, 184), "p0_pl_resp"));
            numPlayerRespawn = CreateDarkNumeric(208, 52, 74, 0, 300, 0, 10m);
            numPlayerRespawn.Value = 50;
            numPlayerRespawn.ValueChanged += delegate(object s, EventArgs e) { UpdateHintsAndSummary(); };
            cardRespawn.Controls.Add(numPlayerRespawn);

            lblPlRespawnHint = CreateFieldLabel("", 288, 55, 104);
            lblPlRespawnHint.ForeColor = AccentCyan;
            cardRespawn.Controls.Add(lblPlRespawnHint);

            cardRespawn.Controls.Add(CreateDivider(14, 90, 378));

            chkVehicleZoom = BindLoc(CreateDarkCheckBox("", 14, 102, 378, true), "p0_zoom_chk");
            chkVehicleZoom.Font = new Font("Segoe UI", 8.75f, FontStyle.Bold);
            chkVehicleZoom.ForeColor = AccentCyan;
            chkVehicleZoom.CheckedChanged += delegate(object s, EventArgs e)
            {
                numVehicleZoom.Enabled = chkVehicleZoom.Checked;
                UpdateSessionSummary();
            };
            cardRespawn.Controls.Add(chkVehicleZoom);

            cardRespawn.Controls.Add(BindLoc(CreateFieldLabel("", 14, 134, 114), "p0_zoom_lbl"));
            numVehicleZoom = CreateDarkNumeric(130, 131, 66, 1.5m, 5.0m, 1, 0.5m);
            numVehicleZoom.Value = 2.5m;
            numVehicleZoom.ValueChanged += delegate(object s, EventArgs e) { UpdateSessionSummary(); };
            cardRespawn.Controls.Add(numVehicleZoom);

            cardRespawn.Controls.Add(BindLoc(CreateFieldLabel("", 202, 134, 190), "p0_zoom_unit"));

            Label lblZoomTip = BindLoc(new Label(), "p0_zoom_tip");
            lblZoomTip.Font = new Font("Segoe UI", 7.75f, FontStyle.Italic);
            lblZoomTip.ForeColor = TextMuted;
            lblZoomTip.Location = new Point(14, 166);
            lblZoomTip.Size = new Size(378, 34);
            cardRespawn.Controls.Add(lblZoomTip);

            page.Controls.Add(cardRespawn);

            DarkCardPanel cardRules = CreateCard(434, 14, 406, 242);
            cardRules.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 378), "p0_c3"));

            Button btnRuleNormal = BindLoc(CreateFlatButton("", 14, 32, 120, 28, BtnNeutral, BtnNeutralHover, ColorEasy, TextPrimary), "rule_norm");
            btnRuleNormal.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            btnRuleNormal.Click += delegate(object s, EventArgs e) { ApplyMatchRulePreset(0); };
            cardRules.Controls.Add(btnRuleNormal);

            Button btnRuleHardcore = BindLoc(CreateFlatButton("", 143, 32, 120, 28, BtnNeutral, BtnNeutralHover, ColorHard, TextPrimary), "rule_hc");
            btnRuleHardcore.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            btnRuleHardcore.Click += delegate(object s, EventArgs e) { ApplyMatchRulePreset(1); };
            cardRules.Controls.Add(btnRuleHardcore);

            Button btnRuleInfantry = BindLoc(CreateFlatButton("", 272, 32, 120, 28, BtnNeutral, BtnNeutralHover, AccentBlue, TextPrimary), "rule_inf");
            btnRuleInfantry.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            btnRuleInfantry.Click += delegate(object s, EventArgs e) { ApplyMatchRulePreset(2); };
            cardRules.Controls.Add(btnRuleInfantry);

            chkRegenHealth = BindLoc(CreateDarkCheckBox("", 14, 72, 378, true), "chk_regen");
            chkKillCam = BindLoc(CreateDarkCheckBox("", 14, 98, 378, true), "chk_killcam");
            chkMiniMap = BindLoc(CreateDarkCheckBox("", 14, 124, 378, true), "chk_minimap");
            chkFriendlyFire = BindLoc(CreateDarkCheckBox("", 14, 150, 378, false), "chk_ff");
            chkAllowVehicles = BindLoc(CreateDarkCheckBox("", 14, 176, 378, true), "chk_veh_allow");
            chkUnlockAll = BindLoc(CreateDarkCheckBox("", 14, 202, 378, true), "chk_unlock");

            EventHandler sumHandler = delegate(object s, EventArgs e) { UpdateSessionSummary(); };
            chkRegenHealth.CheckedChanged += sumHandler;
            chkKillCam.CheckedChanged += sumHandler;
            chkMiniMap.CheckedChanged += sumHandler;
            chkFriendlyFire.CheckedChanged += sumHandler;
            chkAllowVehicles.CheckedChanged += sumHandler;
            chkUnlockAll.CheckedChanged += sumHandler;

            cardRules.Controls.Add(chkRegenHealth);
            cardRules.Controls.Add(chkKillCam);
            cardRules.Controls.Add(chkMiniMap);
            cardRules.Controls.Add(chkFriendlyFire);
            cardRules.Controls.Add(chkAllowVehicles);
            cardRules.Controls.Add(chkUnlockAll);

            page.Controls.Add(cardRules);

            DarkCardPanel cardSummary = CreateCard(434, 268, 406, 214);
            cardSummary.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 378), "p0_c4"));

            lblSessionSummary = new Label();
            lblSessionSummary.Location = new Point(14, 32);
            lblSessionSummary.Size = new Size(378, 120);
            lblSessionSummary.Font = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            lblSessionSummary.ForeColor = TextPrimary;
            lblSessionSummary.BackColor = Color.FromArgb(20, 25, 36);
            lblSessionSummary.Padding = new Padding(8, 6, 8, 6);
            cardSummary.Controls.Add(lblSessionSummary);

            Button btnGoBots = BindLoc(CreateFlatButton("", 14, 164, 114, 34, BtnNeutral, BtnNeutralHover, AccentBlue, TextPrimary), "btn_go_bots");
            btnGoBots.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            btnGoBots.Click += delegate(object s, EventArgs e) { SelectPage(1); };
            cardSummary.Controls.Add(btnGoBots);

            Button btnGoDmg = BindLoc(CreateFlatButton("", 134, 164, 134, 34, BtnNeutral, BtnNeutralHover, AccentOrange, TextPrimary), "btn_go_dmg");
            btnGoDmg.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            btnGoDmg.Click += delegate(object s, EventArgs e) { SelectPage(2); };
            cardSummary.Controls.Add(btnGoDmg);

            Button btnGoRcon = BindLoc(CreateFlatButton("", 274, 164, 118, 34, BtnNeutral, BtnNeutralHover, ColorEasy, TextPrimary), "btn_go_rcon");
            btnGoRcon.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            btnGoRcon.Click += delegate(object s, EventArgs e) { SelectPage(3); };
            cardSummary.Controls.Add(btnGoRcon);

            page.Controls.Add(cardSummary);
        }

        private void BuildPage1Bots()
        {
            Panel page = pages[1];

            DarkCardPanel cardCount = CreateCard(16, 14, 406, 242);
            cardCount.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 378), "p1_c1"));

            cardCount.Controls.Add(BindLoc(CreateFieldLabel("", 14, 32, 190), "p1_bots_lbl"));
            lblBotsRecommended = CreateFieldLabel("", 204, 32, 188);
            lblBotsRecommended.TextAlign = ContentAlignment.TopRight;
            lblBotsRecommended.ForeColor = AccentCyan;
            cardCount.Controls.Add(lblBotsRecommended);

            tbBots = new TrackBar();
            tbBots.Location = new Point(10, 52);
            tbBots.Size = new Size(304, 28);
            tbBots.Minimum = 0;
            tbBots.Maximum = 63;
            tbBots.TickFrequency = 8;
            tbBots.TickStyle = TickStyle.BottomRight;
            tbBots.BackColor = BgCard;
            tbBots.ValueChanged += TbBots_ValueChanged;
            cardCount.Controls.Add(tbBots);

            numBots = CreateDarkNumeric(322, 54, 70, 0, 63, 0, 1m);
            numBots.ValueChanged += NumBots_ValueChanged;
            cardCount.Controls.Add(numBots);

            chkSpawnBothTeams = BindLoc(CreateDarkCheckBox("", 14, 88, 188, true), "p1_both");
            chkAimForHead = BindLoc(CreateDarkCheckBox("", 206, 88, 186, false), "p1_head");
            chkIgnorePermissions = BindLoc(CreateDarkCheckBox("", 14, 114, 378, true), "p1_f12");
            cardCount.Controls.Add(chkSpawnBothTeams);
            cardCount.Controls.Add(chkAimForHead);
            cardCount.Controls.Add(chkIgnorePermissions);

            cardCount.Controls.Add(CreateDivider(14, 144, 378));
            Label lblVehTitle = BindLoc(CreateFieldLabel("", 14, 152, 378), "p1_veh_sub");
            lblVehTitle.ForeColor = AccentOrange;
            cardCount.Controls.Add(lblVehTitle);

            chkUseVehicles = BindLoc(CreateDarkCheckBox("", 14, 174, 214, true), "p1_land");
            chkUseAirVehicles = BindLoc(CreateDarkCheckBox("", 232, 174, 160, true), "p1_heli");
            chkUseJets = BindLoc(CreateDarkCheckBox("", 14, 202, 214, true), "p1_jets");
            cardCount.Controls.Add(chkUseVehicles);
            cardCount.Controls.Add(chkUseAirVehicles);
            cardCount.Controls.Add(chkUseJets);

            page.Controls.Add(cardCount);

            DarkCardPanel cardKits = CreateCard(16, 268, 406, 214);
            cardKits.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 378), "p1_c2"));

            cardKits.Controls.Add(BindLoc(CreateFieldLabel("", 14, 36, 176), "p1_kit"));
            cmbBotKit = CreateDarkComboBox(194, 33, 198);
            cardKits.Controls.Add(cmbBotKit);

            cardKits.Controls.Add(BindLoc(CreateFieldLabel("", 14, 70, 176), "p1_weap"));
            cmbBotWeapon = CreateDarkComboBox(194, 67, 198);
            cardKits.Controls.Add(cmbBotWeapon);

            cardKits.Controls.Add(BindLoc(CreateFieldLabel("", 14, 104, 176), "p1_wset"));
            cmbBotWeaponSet = CreateDarkComboBox(194, 101, 198);
            cardKits.Controls.Add(cmbBotWeaponSet);
            RebuildLocalizedBotCombos();

            cardKits.Controls.Add(CreateDivider(14, 136, 378));
            chkBotsRevive = BindLoc(CreateDarkCheckBox("", 14, 148, 184, true), "p1_revive");
            chkBotsGrenades = BindLoc(CreateDarkCheckBox("", 204, 148, 188, true), "p1_nade");
            chkBotsDeploy = BindLoc(CreateDarkCheckBox("", 14, 176, 378, true), "p1_deploy");
            cardKits.Controls.Add(chkBotsRevive);
            cardKits.Controls.Add(chkBotsGrenades);
            cardKits.Controls.Add(chkBotsDeploy);

            page.Controls.Add(cardKits);

            DarkCardPanel cardDiff = CreateCard(434, 14, 406, 468);
            cardDiff.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 378), "p1_c3"));

            btnVeryEasy = BindLoc(CreatePresetButton("", 14, 36, 90, 32, ColorVeryEasy), "diff_ve");
            btnVeryEasy.Click += delegate(object s, EventArgs e) { ApplyDifficultyPreset(0); };
            cardDiff.Controls.Add(btnVeryEasy);

            btnEasy = BindLoc(CreatePresetButton("", 110, 36, 90, 32, ColorEasy), "diff_e");
            btnEasy.Click += delegate(object s, EventArgs e) { ApplyDifficultyPreset(1); };
            cardDiff.Controls.Add(btnEasy);

            btnMedium = BindLoc(CreatePresetButton("", 206, 36, 90, 32, ColorMedium), "diff_m");
            btnMedium.Click += delegate(object s, EventArgs e) { ApplyDifficultyPreset(2); };
            cardDiff.Controls.Add(btnMedium);

            btnHard = BindLoc(CreatePresetButton("", 302, 36, 90, 32, ColorHard), "diff_h");
            btnHard.Click += delegate(object s, EventArgs e) { ApplyDifficultyPreset(3); };
            cardDiff.Controls.Add(btnHard);

            lblAim = CreateFieldLabel("", 14, 88, 250);
            cardDiff.Controls.Add(lblAim);
            numAim = CreateDarkNumeric(290, 85, 102, 0, 50, 1, 1.0m);
            numAim.ValueChanged += DifficultyNumber_ValueChanged;
            cardDiff.Controls.Add(numAim);

            lblSniperAim = CreateFieldLabel("", 14, 126, 250);
            cardDiff.Controls.Add(lblSniperAim);
            numSniperAim = CreateDarkNumeric(290, 123, 102, 0, 50, 1, 1.0m);
            numSniperAim.ValueChanged += DifficultyNumber_ValueChanged;
            cardDiff.Controls.Add(numSniperAim);

            cardDiff.Controls.Add(BindLoc(CreateFieldLabel("", 14, 164, 250), "p1_first"));
            numFirstShotDelay = CreateDarkNumeric(290, 161, 102, 0, 5, 2, 0.05m);
            numFirstShotDelay.ValueChanged += DifficultyNumber_ValueChanged;
            cardDiff.Controls.Add(numFirstShotDelay);

            cardDiff.Controls.Add(BindLoc(CreateFieldLabel("", 14, 202, 250), "p1_react"));
            numReaction = CreateDarkNumeric(290, 199, 102, 0, 2, 2, 0.1m);
            numReaction.ValueChanged += DifficultyNumber_ValueChanged;
            cardDiff.Controls.Add(numReaction);

            cardDiff.Controls.Add(BindLoc(CreateFieldLabel("", 14, 240, 250), "p1_recoil"));
            numRecoil = CreateDarkNumeric(290, 237, 102, 0, 1, 2, 0.05m);
            numRecoil.ValueChanged += DifficultyNumber_ValueChanged;
            cardDiff.Controls.Add(numRecoil);

            cardDiff.Controls.Add(BindLoc(CreateFieldLabel("", 14, 278, 250), "p1_dmg"));
            numDamage = CreateDarkNumeric(290, 275, 102, 0, 2, 2, 0.05m);
            numDamage.ValueChanged += NumDamage_ValueChanged;
            cardDiff.Controls.Add(numDamage);

            Label lblDiffInfo = BindLoc(new Label(), "p1_info");
            lblDiffInfo.Font = new Font("Segoe UI", 8f, FontStyle.Regular);
            lblDiffInfo.ForeColor = TextMuted;
            lblDiffInfo.BackColor = Color.FromArgb(20, 25, 36);
            lblDiffInfo.Padding = new Padding(8, 6, 8, 6);
            lblDiffInfo.Location = new Point(14, 316);
            lblDiffInfo.Size = new Size(378, 88);
            cardDiff.Controls.Add(lblDiffInfo);

            Button btnGoDmg2 = BindLoc(CreateFlatButton("", 14, 416, 378, 36, BtnNeutral, BtnNeutralHover, AccentBlue, TextPrimary), "p1_go_dmg");
            btnGoDmg2.Font = new Font("Segoe UI", 8.75f, FontStyle.Bold);
            btnGoDmg2.Click += delegate(object s, EventArgs e) { SelectPage(2); };
            cardDiff.Controls.Add(btnGoDmg2);

            page.Controls.Add(cardDiff);
        }

        private void BuildPage2Weapons()
        {
            Panel page = pages[2];

            DarkCardPanel cardPlayer = CreateCard(16, 14, 406, 468);
            cardPlayer.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 378), "p2_c1"));

            chkBoltOneShot = BindLoc(CreateDarkCheckBox("", 14, 32, 378, true), "p2_oneshot");
            chkBoltOneShot.Font = new Font("Segoe UI", 8.75f, FontStyle.Bold);
            chkBoltOneShot.ForeColor = Color.FromArgb(255, 198, 112);
            chkBoltOneShot.CheckedChanged += delegate(object s, EventArgs e)
            {
                SyncBoltSniperCheckboxes();
                UpdateSessionSummary();
            };
            cardPlayer.Controls.Add(chkBoltOneShot);

            Panel pnlSnipers = new Panel();
            pnlSnipers.Location = new Point(14, 58);
            pnlSnipers.Size = new Size(378, 74);
            pnlSnipers.BackColor = Color.FromArgb(20, 25, 36);
            pnlSnipers.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(BorderSubtle, 1f)) e.Graphics.DrawRectangle(p, 0, 0, pnlSnipers.Width - 1, pnlSnipers.Height - 1);
            };

            chkSV98 = CreateDarkCheckBox("SV98", 10, 8, 86, true); chkSV98.BackColor = pnlSnipers.BackColor;
            chkM40A5 = CreateDarkCheckBox("M40A5", 102, 8, 90, true); chkM40A5.BackColor = pnlSnipers.BackColor;
            chkM98B = CreateDarkCheckBox("M98B", 198, 8, 86, true); chkM98B.BackColor = pnlSnipers.BackColor;
            chkL96 = CreateDarkCheckBox("L96", 290, 8, 78, true); chkL96.BackColor = pnlSnipers.BackColor;
            chkJNG90 = CreateDarkCheckBox("JNG-90", 10, 32, 92, true); chkJNG90.BackColor = pnlSnipers.BackColor;

            Label lblSemiNote = BindLoc(new Label(), "p2_semi");
            lblSemiNote.Font = new Font("Segoe UI", 7.5f, FontStyle.Italic);
            lblSemiNote.ForeColor = TextMuted;
            lblSemiNote.Location = new Point(10, 54);
            lblSemiNote.Size = new Size(358, 15);

            pnlSnipers.Controls.Add(chkSV98);
            pnlSnipers.Controls.Add(chkM40A5);
            pnlSnipers.Controls.Add(chkM98B);
            pnlSnipers.Controls.Add(chkL96);
            pnlSnipers.Controls.Add(chkJNG90);
            pnlSnipers.Controls.Add(lblSemiNote);
            cardPlayer.Controls.Add(pnlSnipers);

            cardPlayer.Controls.Add(BindLoc(CreateFieldLabel("", 14, 142, 378), "p2_pl_hdr"));

            numPlAssault = AddDmgGridRow(cardPlayer, "w_assault", 14, 168, 0.2m, 5.0m, 1.0m);
            numPlCarbine = AddDmgGridRow(cardPlayer, "w_carbine", 14, 204, 0.2m, 5.0m, 1.0m);
            numPlLMG = AddDmgGridRow(cardPlayer, "w_lmg", 14, 240, 0.2m, 5.0m, 1.0m);
            numPlPDW = AddDmgGridRow(cardPlayer, "w_pdw", 14, 276, 0.2m, 5.0m, 1.0m);
            numPlBoltSniper = AddDmgGridRow(cardPlayer, "w_bolt", 14, 312, 0.2m, 5.0m, 1.0m);

            numPlSemiSniper = AddDmgGridRow(cardPlayer, "w_semi", 208, 168, 0.2m, 5.0m, 1.0m);
            numPlShotgun = AddDmgGridRow(cardPlayer, "w_shotgun", 208, 204, 0.2m, 5.0m, 1.0m);
            numPlPistol = AddDmgGridRow(cardPlayer, "w_pistol", 208, 240, 0.2m, 5.0m, 1.0m);
            numPlKnife = AddDmgGridRow(cardPlayer, "w_knife", 208, 276, 0.2m, 5.0m, 1.0m);
            numPlVehicles = AddDmgGridRow(cardPlayer, "w_pl_veh", 208, 312, 0.2m, 5.0m, 1.0m);

            Label lblPlTip = BindLoc(new Label(), "p2_pl_tip");
            lblPlTip.Font = new Font("Segoe UI", 8f, FontStyle.Italic);
            lblPlTip.ForeColor = TextMuted;
            lblPlTip.Location = new Point(14, 354);
            lblPlTip.Size = new Size(378, 44);
            cardPlayer.Controls.Add(lblPlTip);

            Button btnResetPlayer = BindLoc(CreateFlatButton("", 14, 414, 378, 36, BtnNeutral, BtnNeutralHover, BorderSubtle, TextPrimary), "p2_reset_pl");
            btnResetPlayer.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnResetPlayer.Click += delegate(object s, EventArgs e) { SetAllPlayerDamageControls(1.00m); };
            cardPlayer.Controls.Add(btnResetPlayer);

            page.Controls.Add(cardPlayer);

            DarkCardPanel cardBotDmg = CreateCard(434, 14, 406, 468);
            cardBotDmg.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 378), "p2_c2"));

            Panel pnlGlobal = new Panel();
            pnlGlobal.Location = new Point(14, 34);
            pnlGlobal.Size = new Size(378, 68);
            pnlGlobal.BackColor = Color.FromArgb(20, 25, 36);
            pnlGlobal.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(BorderSubtle, 1f)) e.Graphics.DrawRectangle(p, 0, 0, pnlGlobal.Width - 1, pnlGlobal.Height - 1);
            };

            Label lblGlob = BindLoc(CreateFieldLabel("", 10, 12, 264), "p2_glob");
            lblGlob.ForeColor = TextPrimary;
            pnlGlobal.Controls.Add(lblGlob);
            numGlobalBullet = CreateDarkNumeric(282, 9, 82, 20, 300, 0, 5m);
            numGlobalBullet.Value = 100;
            pnlGlobal.Controls.Add(numGlobalBullet);

            Label lblGlobHint = BindLoc(CreateFieldLabel("", 10, 40, 356), "p2_glob_hint");
            lblGlobHint.Font = new Font("Segoe UI", 7.75f, FontStyle.Italic);
            pnlGlobal.Controls.Add(lblGlobHint);
            cardBotDmg.Controls.Add(pnlGlobal);

            cardBotDmg.Controls.Add(BindLoc(CreateFieldLabel("", 14, 114, 378), "p2_bot_hdr"));

            numBotAssault = AddDmgGridRow(cardBotDmg, "wb_assault", 14, 142, 0.0m, 2.0m, 0.45m);
            numBotCarabine = AddDmgGridRow(cardBotDmg, "w_carbine", 14, 180, 0.0m, 2.0m, 0.45m);
            numBotLMG = AddDmgGridRow(cardBotDmg, "w_lmg", 14, 218, 0.0m, 2.0m, 0.45m);
            numBotPDW = AddDmgGridRow(cardBotDmg, "w_pdw", 14, 256, 0.0m, 2.0m, 0.45m);
            numBotSniper = AddDmgGridRow(cardBotDmg, "wb_sniper", 14, 294, 0.0m, 2.0m, 0.45m);

            numBotShotgun = AddDmgGridRow(cardBotDmg, "w_shotgun", 208, 142, 0.0m, 2.0m, 0.45m);
            numBotPistol = AddDmgGridRow(cardBotDmg, "w_pistol", 208, 180, 0.0m, 2.0m, 0.45m);
            numBotKnife = AddDmgGridRow(cardBotDmg, "w_knife", 208, 218, 0.0m, 2.0m, 0.45m);
            numBotVehicles = AddDmgGridRow(cardBotDmg, "wb_veh", 208, 256, 0.0m, 2.0m, 0.45m);

            Label lblBotDmgTip = BindLoc(new Label(), "p2_bot_tip");
            lblBotDmgTip.Font = new Font("Segoe UI", 8f, FontStyle.Italic);
            lblBotDmgTip.ForeColor = TextMuted;
            lblBotDmgTip.Location = new Point(14, 344);
            lblBotDmgTip.Size = new Size(378, 52);
            cardBotDmg.Controls.Add(lblBotDmgTip);

            Button btnSyncBotDmg = BindLoc(CreateFlatButton("", 14, 414, 378, 36, BtnNeutral, BtnNeutralHover, AccentBlue, TextPrimary), "p2_sync_bot");
            btnSyncBotDmg.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnSyncBotDmg.Click += delegate(object s, EventArgs e) { SetAllBotDamageControls(numDamage.Value); };
            cardBotDmg.Controls.Add(btnSyncBotDmg);

            page.Controls.Add(cardBotDmg);
        }

        private NumericUpDown AddDmgGridRow(Control parent, string locKey, int x, int y, decimal min, decimal max, decimal defVal)
        {
            Label lbl = BindLoc(CreateFieldLabel("", x, y + 3, 112), locKey);
            lbl.ForeColor = TextPrimary;
            parent.Controls.Add(lbl);
            NumericUpDown nud = CreateDarkNumeric(x + 114, y, 70, min, max, 2, 0.1m);
            nud.Value = defVal;
            parent.Controls.Add(nud);
            return nud;
        }

        private void BuildPage3LiveRcon()
        {
            Panel page = pages[3];

            DarkCardPanel cardLive = CreateCard(16, 14, 824, 112);
            cardLive.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 640), "p3_c1"));

            lblRconState = CreateFieldLabel("", 14, 36, 360);
            lblRconState.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            lblRconState.ForeColor = TextMuted;
            cardLive.Controls.Add(lblRconState);

            lblRconMapMode = CreateFieldLabel("", 14, 64, 360);
            lblRconMapMode.ForeColor = TextPrimary;
            cardLive.Controls.Add(lblRconMapMode);

            lblRconTickets = CreateFieldLabel("", 386, 38, 286);
            lblRconTickets.ForeColor = AccentOrange;
            lblRconTickets.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            cardLive.Controls.Add(lblRconTickets);

            lblRconPlayers = CreateFieldLabel("", 386, 64, 286);
            lblRconPlayers.ForeColor = AccentCyan;
            cardLive.Controls.Add(lblRconPlayers);

            Button btnRefresh = BindLoc(CreateFlatButton("", 686, 26, 124, 32, BtnNeutral, BtnNeutralHover, AccentBlue, TextPrimary), "p3_refresh");
            btnRefresh.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            btnRefresh.Click += delegate(object s, EventArgs e) { TriggerLiveStatusPoll(true); };
            cardLive.Controls.Add(btnRefresh);

            chkRconAutoRefresh = BindLoc(CreateDarkCheckBox("", 686, 68, 126, true), "p3_autoref");
            cardLive.Controls.Add(chkRconAutoRefresh);

            page.Controls.Add(cardLive);

            DarkCardPanel cardActions = CreateCard(16, 136, 824, 132);
            cardActions.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 796), "p3_c2"));

            Button btnChangeMap = BindLoc(CreateFlatButton("", 14, 36, 224, 34, AccentOrange, AccentOrangeHover, AccentOrange, Color.White), "p3_chgmap");
            btnChangeMap.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnChangeMap.Click += BtnRconChangeMap_Click;
            cardActions.Controls.Add(btnChangeMap);

            Button btnRestart = BindLoc(CreateFlatButton("", 248, 36, 174, 34, BtnNeutral, BtnNeutralHover, AccentBlue, TextPrimary), "p3_restart");
            btnRestart.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnRestart.Click += delegate(object s, EventArgs e) { ExecuteRconQuickCommand("mapList.restartRound"); };
            cardActions.Controls.Add(btnRestart);

            Button btnNext = BindLoc(CreateFlatButton("", 432, 36, 154, 34, BtnNeutral, BtnNeutralHover, AccentBlue, TextPrimary), "p3_next");
            btnNext.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnNext.Click += delegate(object s, EventArgs e) { ExecuteRconQuickCommand("mapList.runNextRound"); };
            cardActions.Controls.Add(btnNext);

            Button btnShut = BindLoc(CreateFlatButton("", 596, 36, 214, 34, BtnNeutral, BtnNeutralHover, ColorHard, TextPrimary), "p3_shut");
            btnShut.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnShut.Click += delegate(object s, EventArgs e) { ExecuteRconQuickCommand("admin.shutDown"); };
            cardActions.Controls.Add(btnShut);

            cardActions.Controls.Add(BindLoc(CreateFieldLabel("", 14, 88, 102), "p3_chat"));
            txtRconChat = CreateDarkTextBox(118, 85, 356, false);
            cardActions.Controls.Add(txtRconChat);

            Button btnSay = BindLoc(CreateFlatButton("", 484, 83, 126, 28, BtnNeutral, BtnNeutralHover, ColorEasy, TextPrimary), "p3_say");
            btnSay.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            btnSay.Click += BtnRconSay_Click;
            cardActions.Controls.Add(btnSay);

            Button btnCopyLocal = BindLoc(CreateFlatButton("", 620, 83, 190, 28, BtnNeutral, BtnNeutralHover, AccentCyan, TextPrimary), "p3_copy");
            btnCopyLocal.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            btnCopyLocal.Click += delegate(object s, EventArgs e) { CopyLocalConnectCommand(); };
            cardActions.Controls.Add(btnCopyLocal);

            page.Controls.Add(cardActions);

            DarkCardPanel cardConsole = CreateCard(16, 278, 824, 204);
            cardConsole.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 796), "p3_c3"));

            txtRconLog = new TextBox();
            txtRconLog.Location = new Point(14, 32);
            txtRconLog.Size = new Size(796, 122);
            txtRconLog.Multiline = true;
            txtRconLog.ReadOnly = true;
            txtRconLog.ScrollBars = ScrollBars.Vertical;
            txtRconLog.BackColor = Color.FromArgb(14, 18, 26);
            txtRconLog.ForeColor = Color.FromArgb(180, 226, 200);
            txtRconLog.BorderStyle = BorderStyle.FixedSingle;
            txtRconLog.Font = new Font("Consolas", 8.75f, FontStyle.Regular);
            txtRconLog.Text = "RCON console ready (e.g. serverInfo, vars.gameModeCounter 500)." + Environment.NewLine;
            cardConsole.Controls.Add(txtRconLog);

            txtRconCmd = CreateDarkTextBox(14, 164, 666, false);
            txtRconCmd.Font = new Font("Consolas", 9f, FontStyle.Regular);
            txtRconCmd.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    SendCustomRconFromBox();
                }
            };
            cardConsole.Controls.Add(txtRconCmd);

            Button btnSend = BindLoc(CreateFlatButton("", 690, 162, 120, 28, AccentBlue, AccentBlue, AccentBlue, Color.White), "p3_send");
            btnSend.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnSend.Click += delegate(object s, EventArgs e) { SendCustomRconFromBox(); };
            cardConsole.Controls.Add(btnSend);

            page.Controls.Add(cardConsole);
        }

        private void BuildPage4Profiles()
        {
            Panel page = pages[4];

            DarkCardPanel cardProf = CreateCard(16, 14, 406, 468);
            cardProf.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 378), "p4_c1"));

            lstProfiles = new ListBox();
            lstProfiles.Location = new Point(14, 34);
            lstProfiles.Size = new Size(378, 252);
            lstProfiles.BackColor = Color.FromArgb(20, 25, 36);
            lstProfiles.ForeColor = TextPrimary;
            lstProfiles.BorderStyle = BorderStyle.FixedSingle;
            lstProfiles.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            lstProfiles.SelectedIndexChanged += delegate(object s, EventArgs e)
            {
                if (lstProfiles.SelectedItem != null) txtProfileName.Text = lstProfiles.SelectedItem.ToString();
            };
            lstProfiles.DoubleClick += delegate(object s, EventArgs e) { LoadSelectedProfileFromList(); };
            cardProf.Controls.Add(lstProfiles);

            cardProf.Controls.Add(BindLoc(CreateFieldLabel("", 14, 296, 378), "p4_name"));
            txtProfileName = CreateDarkTextBox(14, 316, 378, false);
            cardProf.Controls.Add(txtProfileName);

            Button btnLoad = BindLoc(CreateFlatButton("", 14, 354, 184, 38, AccentOrange, AccentOrangeHover, AccentOrange, Color.White), "p4_load");
            btnLoad.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnLoad.Click += delegate(object s, EventArgs e) { LoadSelectedProfileFromList(); };
            cardProf.Controls.Add(btnLoad);

            Button btnSaveP = BindLoc(CreateFlatButton("", 208, 354, 184, 38, BtnNeutral, BtnNeutralHover, AccentBlue, TextPrimary), "p4_save");
            btnSaveP.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnSaveP.Click += BtnSaveProfile_Click;
            cardProf.Controls.Add(btnSaveP);

            Button btnDel = BindLoc(CreateFlatButton("", 14, 404, 184, 34, BtnNeutral, BtnNeutralHover, ColorHard, TextPrimary), "p4_del");
            btnDel.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnDel.Click += BtnDeleteProfile_Click;
            cardProf.Controls.Add(btnDel);

            Button btnOpenDir = BindLoc(CreateFlatButton("", 208, 404, 184, 34, BtnNeutral, BtnNeutralHover, BorderSubtle, TextPrimary), "p4_dir");
            btnOpenDir.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnOpenDir.Click += delegate(object s, EventArgs e)
            {
                try { Process.Start("explorer.exe", PortableStorage.GetProfilesDirectory()); }
                catch { }
            };
            cardProf.Controls.Add(btnOpenDir);

            page.Controls.Add(cardProf);

            DarkCardPanel cardTemplates = CreateCard(434, 14, 406, 468);
            cardTemplates.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 378), "p4_c2"));

            Button tpl1 = BindLoc(CreateFlatButton("", 14, 38, 378, 66, BtnNeutral, BtnNeutralHover, AccentOrange, TextPrimary), "p4_t1");
            tpl1.TextAlign = ContentAlignment.MiddleLeft;
            tpl1.Padding = new Padding(10, 0, 6, 0);
            tpl1.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            tpl1.Click += delegate(object s, EventArgs e) { ApplyBuiltInTemplate(0); };
            cardTemplates.Controls.Add(tpl1);

            Button tpl2 = BindLoc(CreateFlatButton("", 14, 116, 378, 66, BtnNeutral, BtnNeutralHover, AccentBlue, TextPrimary), "p4_t2");
            tpl2.TextAlign = ContentAlignment.MiddleLeft;
            tpl2.Padding = new Padding(10, 0, 6, 0);
            tpl2.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            tpl2.Click += delegate(object s, EventArgs e) { ApplyBuiltInTemplate(1); };
            cardTemplates.Controls.Add(tpl2);

            Button tpl3 = BindLoc(CreateFlatButton("", 14, 194, 378, 66, BtnNeutral, BtnNeutralHover, ColorHard, TextPrimary), "p4_t3");
            tpl3.TextAlign = ContentAlignment.MiddleLeft;
            tpl3.Padding = new Padding(10, 0, 6, 0);
            tpl3.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            tpl3.Click += delegate(object s, EventArgs e) { ApplyBuiltInTemplate(2); };
            cardTemplates.Controls.Add(tpl3);

            Label lblPortNote = BindLoc(new Label(), "p4_note");
            lblPortNote.Font = new Font("Segoe UI", 8.25f, FontStyle.Regular);
            lblPortNote.ForeColor = TextMuted;
            lblPortNote.BackColor = Color.FromArgb(20, 25, 36);
            lblPortNote.Padding = new Padding(10, 10, 10, 10);
            lblPortNote.Location = new Point(14, 276);
            lblPortNote.Size = new Size(378, 174);
            cardTemplates.Controls.Add(lblPortNote);

            page.Controls.Add(cardTemplates);
        }

        private void BuildPage5System()
        {
            Panel page = pages[5];

            DarkCardPanel cardPaths = CreateCard(16, 14, 824, 222);
            cardPaths.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 796), "p5_c1"));

            cardPaths.Controls.Add(BindLoc(CreateFieldLabel("", 14, 38, 152), "p5_srvdir"));
            txtServerFolder = CreateDarkTextBox(170, 35, 424, false);
            cardPaths.Controls.Add(txtServerFolder);

            Button btnBrowseDir = BindLoc(CreateFlatButton("", 602, 33, 98, 27, BtnNeutral, BtnNeutralHover, BorderSubtle, TextPrimary), "p5_btn_dir");
            btnBrowseDir.Click += BtnBrowseServerFolder_Click;
            cardPaths.Controls.Add(btnBrowseDir);

            Button btnAutoAll = BindLoc(CreateFlatButton("", 708, 33, 102, 27, BtnNeutral, BtnNeutralHover, AccentCyan, TextPrimary), "p5_btn_auto");
            btnAutoAll.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            btnAutoAll.Click += BtnAutoDetectAll_Click;
            cardPaths.Controls.Add(btnAutoAll);

            cardPaths.Controls.Add(BindLoc(CreateFieldLabel("", 14, 76, 152), "p5_srvexe"));
            txtServerPath = CreateDarkTextBox(170, 73, 530, true);
            cardPaths.Controls.Add(txtServerPath);

            Button btnBrSrv = BindLoc(CreateFlatButton("", 708, 71, 102, 27, BtnNeutral, BtnNeutralHover, BorderSubtle, TextPrimary), "p5_browse");
            btnBrSrv.Click += delegate(object s, EventArgs e) { BrowseExecutable("VU Server (vu.exe / .lnk)", txtServerPath); };
            cardPaths.Controls.Add(btnBrSrv);

            cardPaths.Controls.Add(BindLoc(CreateFieldLabel("", 14, 114, 152), "p5_vuexe"));
            txtVuPath = CreateDarkTextBox(170, 111, 530, true);
            cardPaths.Controls.Add(txtVuPath);

            Button btnBrVu = BindLoc(CreateFlatButton("", 708, 109, 102, 27, BtnNeutral, BtnNeutralHover, BorderSubtle, TextPrimary), "p5_browse");
            btnBrVu.Click += delegate(object s, EventArgs e) { BrowseExecutable("VU Client (vu.exe / .lnk)", txtVuPath); };
            cardPaths.Controls.Add(btnBrVu);

            cardPaths.Controls.Add(BindLoc(CreateFieldLabel("", 14, 154, 86), "p5_gport"));
            numGamePort = CreateDarkNumeric(102, 151, 74, 1024, 65535, 0, 1m);
            numGamePort.Value = 25200;
            cardPaths.Controls.Add(numGamePort);

            cardPaths.Controls.Add(BindLoc(CreateFieldLabel("", 194, 154, 86), "p5_rport"));
            numRconPort = CreateDarkNumeric(282, 151, 74, 1024, 65535, 0, 1m);
            numRconPort.Value = 47200;
            cardPaths.Controls.Add(numRconPort);

            cardPaths.Controls.Add(BindLoc(CreateFieldLabel("", 374, 154, 146), "p5_rpwd"));
            txtRconPassword = CreateDarkTextBox(524, 151, 176, false);
            txtRconPassword.Text = "vulocal123";
            cardPaths.Controls.Add(txtRconPassword);

            lblDataDirInfo = CreateFieldLabel("Portable data: " + PortableStorage.GetDataDirectory(), 14, 190, 796);
            lblDataDirInfo.Font = new Font("Segoe UI", 7.75f, FontStyle.Italic);
            cardPaths.Controls.Add(lblDataDirInfo);

            page.Controls.Add(cardPaths);

            DarkCardPanel cardPerf = CreateCard(16, 248, 406, 234);
            cardPerf.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 378), "p5_c2"));

            chkAntiLag = BindLoc(CreateDarkCheckBox("", 14, 38, 378, true), "p5_antilag");
            cardPerf.Controls.Add(chkAntiLag);

            chkLaunchVu = BindLoc(CreateDarkCheckBox("", 14, 68, 378, true), "p5_launchvu");
            chkLaunchVu.CheckedChanged += delegate(object s, EventArgs e)
            {
                numVuDelay.Enabled = chkLaunchVu.Checked;
                UpdateLaunchButtonText();
            };
            cardPerf.Controls.Add(chkLaunchVu);

            cardPerf.Controls.Add(BindLoc(CreateFieldLabel("", 34, 100, 194), "p5_maxwait"));
            numVuDelay = CreateDarkNumeric(232, 97, 62, 0, 90, 0, 5m);
            numVuDelay.Value = 45;
            cardPerf.Controls.Add(numVuDelay);
            cardPerf.Controls.Add(BindLoc(CreateFieldLabel("", 300, 100, 36), "p5_sec"));

            chkAutoCloseServer = BindLoc(CreateDarkCheckBox("", 14, 134, 378, true), "p5_autoclose");
            chkAutoCloseServer.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            chkAutoCloseServer.ForeColor = AccentCyan;
            cardPerf.Controls.Add(chkAutoCloseServer);

            Label lblPerfTip = BindLoc(new Label(), "p5_perftip");
            lblPerfTip.Font = new Font("Segoe UI", 7.75f, FontStyle.Italic);
            lblPerfTip.ForeColor = TextMuted;
            lblPerfTip.Location = new Point(14, 168);
            lblPerfTip.Size = new Size(378, 52);
            cardPerf.Controls.Add(lblPerfTip);

            page.Controls.Add(cardPerf);

            DarkCardPanel cardDiag = CreateCard(434, 248, 406, 234);
            cardDiag.Controls.Add(BindLoc(CreateSectionTitle("", 14, 10, 378), "p5_c3"));

            lblDiagVu = CreateFieldLabel("", 14, 38, 378);
            lblDiagKey = CreateFieldLabel("", 14, 66, 378);
            lblDiagFunBots = CreateFieldLabel("", 14, 94, 378);
            lblDiagUserTweaks = CreateFieldLabel("", 14, 122, 378);
            cardDiag.Controls.Add(lblDiagVu);
            cardDiag.Controls.Add(lblDiagKey);
            cardDiag.Controls.Add(lblDiagFunBots);
            cardDiag.Controls.Add(lblDiagUserTweaks);

            Button btnRescan = BindLoc(CreateFlatButton("", 14, 174, 138, 38, BtnNeutral, BtnNeutralHover, BorderSubtle, TextPrimary), "p5_rescan");
            btnRescan.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnRescan.Click += delegate(object s, EventArgs e)
            {
                RefreshDiagnostics();
                SetStatus(Loc.T("st_ready"), AccentCyan);
            };
            cardDiag.Controls.Add(btnRescan);

            Button btnInstallMod = BindLoc(CreateFlatButton("", 162, 174, 230, 38, BtnNeutral, BtnNeutralHover, AccentBlue, TextPrimary), "p5_install");
            btnInstallMod.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnInstallMod.Click += BtnInstallTweaks_Click;
            cardDiag.Controls.Add(btnInstallMod);

            page.Controls.Add(cardDiag);
        }

        // ===== CONTROLES UI REUTILIZABLES =====

        private DarkCardPanel CreateCard(int x, int y, int width, int height)
        {
            DarkCardPanel panel = new DarkCardPanel();
            panel.Location = new Point(x, y);
            panel.Size = new Size(width, height);
            panel.BackColor = BgCard;
            panel.BorderColor = BorderSubtle;
            return panel;
        }

        private Panel CreateDivider(int x, int y, int width)
        {
            Panel p = new Panel();
            p.Location = new Point(x, y);
            p.Size = new Size(width, 1);
            p.BackColor = BorderSubtle;
            return p;
        }

        private Label CreateSectionTitle(string text, int x, int y, int width)
        {
            Label lbl = new Label();
            lbl.UseMnemonic = false;
            lbl.Text = text;
            lbl.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            lbl.ForeColor = AccentOrange;
            lbl.Location = new Point(x, y);
            lbl.Size = new Size(width, 16);
            return lbl;
        }

        private Label CreateFieldLabel(string text, int x, int y, int width)
        {
            Label lbl = new Label();
            lbl.UseMnemonic = false;
            lbl.Text = text;
            lbl.Font = new Font("Segoe UI", 8.25f, FontStyle.Regular);
            lbl.ForeColor = TextMuted;
            lbl.Location = new Point(x, y);
            lbl.Size = new Size(width, 18);
            return lbl;
        }

        private ComboBox CreateDarkComboBox(int x, int y, int width)
        {
            ComboBox cb = new ComboBox();
            cb.Location = new Point(x, y);
            cb.Size = new Size(width, 25);
            cb.DropDownStyle = ComboBoxStyle.DropDownList;
            cb.FlatStyle = FlatStyle.Flat;
            cb.BackColor = BgInput;
            cb.ForeColor = TextPrimary;
            cb.DrawMode = DrawMode.OwnerDrawFixed;
            cb.ItemHeight = 19;
            cb.DrawItem += DarkComboBox_DrawItem;
            return cb;
        }

        private void DarkComboBox_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            ComboBox cb = sender as ComboBox;
            if (cb == null) return;

            bool isSelected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color bg = isSelected ? AccentOrange : BgInput;
            Color fg = isSelected ? Color.White : TextPrimary;

            using (SolidBrush bgBrush = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(bgBrush, e.Bounds);
            }

            MapEntry mapItem = cb.Items[e.Index] as MapEntry;
            if (mapItem != null)
            {
                Color badgeColor = mapItem.PlayerSize == 64 ? AccentOrange : (mapItem.PlayerSize == 32 ? AccentBlue : ColorEasy);
                if (isSelected) badgeColor = Color.FromArgb(28, 30, 38);

                Rectangle badgeRect = new Rectangle(e.Bounds.X + 4, e.Bounds.Y + 2, 30, e.Bounds.Height - 4);
                using (SolidBrush bBrush = new SolidBrush(badgeColor))
                {
                    e.Graphics.FillRectangle(bBrush, badgeRect);
                }
                TextRenderer.DrawText(e.Graphics, mapItem.PlayerSize.ToString(CultureInfo.InvariantCulture), cb.Font, badgeRect, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

                string label = string.Format("{0}  [{1}]  ({2})", mapItem.DisplayName, mapItem.PackName, mapItem.Code);
                Rectangle textRect = new Rectangle(e.Bounds.X + 39, e.Bounds.Y + 1, e.Bounds.Width - 43, e.Bounds.Height - 2);
                TextRenderer.DrawText(e.Graphics, label, cb.Font, textRect, fg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                return;
            }

            string text = cb.Items[e.Index].ToString();
            Rectangle defaultRect = new Rectangle(e.Bounds.X + 6, e.Bounds.Y + 1, e.Bounds.Width - 10, e.Bounds.Height - 2);
            TextRenderer.DrawText(e.Graphics, text, cb.Font, defaultRect, fg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private TextBox CreateDarkTextBox(int x, int y, int width, bool readOnly)
        {
            TextBox tb = new TextBox();
            tb.Location = new Point(x, y);
            tb.Size = new Size(width, 23);
            tb.BackColor = BgInput;
            tb.ForeColor = TextPrimary;
            tb.BorderStyle = BorderStyle.FixedSingle;
            tb.ReadOnly = readOnly;
            return tb;
        }

        private NumericUpDown CreateDarkNumeric(int x, int y, int width, decimal min, decimal max, int decimalPlaces, decimal increment)
        {
            NumericUpDown nud = new NumericUpDown();
            nud.Location = new Point(x, y);
            nud.Size = new Size(width, 23);
            nud.BackColor = BgInput;
            nud.ForeColor = TextPrimary;
            nud.BorderStyle = BorderStyle.FixedSingle;
            nud.Minimum = min;
            nud.Maximum = max;
            nud.DecimalPlaces = decimalPlaces;
            nud.Increment = increment;
            nud.TextAlign = HorizontalAlignment.Right;
            return nud;
        }

        private CheckBox CreateDarkCheckBox(string text, int x, int y, int width, bool defaultChecked)
        {
            CheckBox chk = new CheckBox();
            chk.UseMnemonic = false;
            chk.Text = text;
            chk.Location = new Point(x, y);
            chk.Size = new Size(width, 22);
            chk.ForeColor = TextPrimary;
            chk.BackColor = BgCard;
            chk.Checked = defaultChecked;
            chk.Cursor = Cursors.Hand;
            return chk;
        }

        private Button CreateFlatButton(string text, int x, int y, int width, int height, Color bg, Color hoverBg, Color border, Color fg)
        {
            Button btn = new Button();
            btn.UseMnemonic = false;
            btn.Text = text;
            btn.Location = new Point(x, y);
            btn.Size = new Size(width, height);
            btn.FlatStyle = FlatStyle.Flat;
            btn.BackColor = bg;
            btn.ForeColor = fg;
            btn.UseVisualStyleBackColor = false;
            btn.Cursor = Cursors.Hand;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = border;
            btn.FlatAppearance.MouseOverBackColor = hoverBg;
            btn.FlatAppearance.MouseDownBackColor = border;
            return btn;
        }

        private Button CreateFilterButton(string text, int x, int y, int width, int height, Color accent)
        {
            Button btn = CreateFlatButton(text, x, y, width, height, BtnNeutral, BtnNeutralHover, BorderSubtle, TextPrimary);
            btn.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            btn.Tag = accent;
            return btn;
        }

        private Button CreatePresetButton(string text, int x, int y, int width, int height, Color accent)
        {
            Button btn = CreateFlatButton(text, x, y, width, height, BtnNeutral, BtnNeutralHover, accent, TextPrimary);
            btn.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            btn.Tag = accent;
            return btn;
        }

        private void HighlightFilterButton(Button activeButton)
        {
            Button[] buttons = new Button[] { btnSizeAll, btnSize64, btnSize32, btnSize16 };
            for (int i = 0; i < buttons.Length; i++)
            {
                Button b = buttons[i];
                Color accent = (Color)b.Tag;
                if (b == activeButton)
                {
                    b.BackColor = accent;
                    b.ForeColor = Color.White;
                    b.FlatAppearance.BorderColor = accent;
                    b.FlatAppearance.MouseOverBackColor = accent;
                }
                else
                {
                    b.BackColor = BtnNeutral;
                    b.ForeColor = TextPrimary;
                    b.FlatAppearance.BorderColor = BorderSubtle;
                    b.FlatAppearance.MouseOverBackColor = BtnNeutralHover;
                }
            }
        }

        private void HighlightPresetButton(Button activeButton)
        {
            Button[] buttons = new Button[] { btnVeryEasy, btnEasy, btnMedium, btnHard };
            for (int i = 0; i < buttons.Length; i++)
            {
                Button b = buttons[i];
                Color accent = (Color)b.Tag;
                if (b == activeButton)
                {
                    b.BackColor = accent;
                    b.ForeColor = Color.White;
                    b.FlatAppearance.MouseOverBackColor = accent;
                }
                else
                {
                    b.BackColor = BtnNeutral;
                    b.ForeColor = TextPrimary;
                    b.FlatAppearance.MouseOverBackColor = BtnNeutralHover;
                }
            }
        }

        // ===== LOGICA DE MAPAS, REGLAS, BOTS Y PRESETS =====

        private void ApplySizeFilter(int playerSize, bool autoAdjustBots)
        {
            if (playerSize == 64) HighlightFilterButton(btnSize64);
            else if (playerSize == 32) HighlightFilterButton(btnSize32);
            else if (playerSize == 16) HighlightFilterButton(btnSize16);
            else HighlightFilterButton(btnSizeAll);

            MapEntry prevMap = cmbMap.SelectedItem as MapEntry;
            KeyLabelItem prevMode = cmbMode.SelectedItem as KeyLabelItem;
            string prevModeCode = prevMode != null ? prevMode.Key : null;

            isUpdatingControls = true;
            try
            {
                cmbMap.BeginUpdate();
                cmbMap.Items.Clear();

                int indexToSelect = 0;
                for (int i = 0; i < allMaps.Count; i++)
                {
                    MapEntry m = allMaps[i];
                    if (playerSize == 0 || m.PlayerSize == playerSize)
                    {
                        int addedIndex = cmbMap.Items.Add(m);
                        if (prevMap != null && string.Equals(m.Code, prevMap.Code, StringComparison.OrdinalIgnoreCase))
                        {
                            indexToSelect = addedIndex;
                        }
                    }
                }
                cmbMap.EndUpdate();

                if (cmbMap.Items.Count > 0) cmbMap.SelectedIndex = indexToSelect;
                RefreshModesForSelectedMap(prevModeCode);

                if (autoAdjustBots && playerSize > 0)
                {
                    int suggested = PortableStorage.GetHardwareRecommendedBots(playerSize);
                    tbBots.Value = suggested;
                    numBots.Value = suggested;
                    SetStatus(string.Format("Filtro {0} jug.: sugerido para tu CPU ({1} hilos) = {2} bots.", playerSize, Environment.ProcessorCount, suggested), AccentCyan);
                }
            }
            finally
            {
                isUpdatingControls = false;
            }
            UpdateSessionSummary();
        }

        private void CmbMap_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (isUpdatingControls) return;
            KeyLabelItem prevMode = cmbMode.SelectedItem as KeyLabelItem;
            string prevModeCode = prevMode != null ? prevMode.Key : null;
            isUpdatingControls = true;
            try
            {
                RefreshModesForSelectedMap(prevModeCode);
            }
            finally
            {
                isUpdatingControls = false;
            }
            UpdateSessionSummary();
        }

        private void RefreshModesForSelectedMap(string preferredModeCode)
        {
            MapEntry selectedMap = cmbMap.SelectedItem as MapEntry;
            if (selectedMap == null) return;

            int smoothCap = PortableStorage.GetHardwareRecommendedBots(selectedMap.PlayerSize);
            lblBotsRecommended.Text = Loc.TF("bots_rec", smoothCap, selectedMap.RecommendedBots);

            cmbMode.BeginUpdate();
            cmbMode.Items.Clear();

            int selectIdx = 0;
            for (int i = 0; i < selectedMap.ValidModes.Length; i++)
            {
                string code = selectedMap.ValidModes[i];
                string display = Loc.ModeName(code);
                int idx = cmbMode.Items.Add(new KeyLabelItem(display, code));
                if (!string.IsNullOrEmpty(preferredModeCode) && string.Equals(code, preferredModeCode, StringComparison.OrdinalIgnoreCase))
                {
                    selectIdx = idx;
                }
            }
            cmbMode.EndUpdate();
            if (cmbMode.Items.Count > 0) cmbMode.SelectedIndex = selectIdx;
        }

        private void ApplyMatchRulePreset(int mode)
        {
            isUpdatingControls = true;
            try
            {
                if (mode == 0)
                {
                    // Normal
                    chkRegenHealth.Checked = true;
                    chkKillCam.Checked = true;
                    chkMiniMap.Checked = true;
                    chkFriendlyFire.Checked = false;
                    chkAllowVehicles.Checked = true;
                    chkUnlockAll.Checked = true;
                    SetNumericClamped(numGlobalBullet, 100);
                    SetStatus("Reglas aplicadas: Modo Normal.", ColorEasy);
                }
                else if (mode == 1)
                {
                    // Hardcore
                    chkRegenHealth.Checked = false;
                    chkKillCam.Checked = false;
                    chkMiniMap.Checked = false;
                    chkFriendlyFire.Checked = true;
                    chkAllowVehicles.Checked = true;
                    chkUnlockAll.Checked = true;
                    SetNumericClamped(numGlobalBullet, 125);
                    SetStatus("Reglas aplicadas: Modo Hardcore (da\u00f1o 125%, sin minimapa ni regeneraci\u00f3n).", ColorHard);
                }
                else
                {
                    // Solo Infanteria
                    chkRegenHealth.Checked = true;
                    chkKillCam.Checked = true;
                    chkMiniMap.Checked = true;
                    chkFriendlyFire.Checked = false;
                    chkAllowVehicles.Checked = false;
                    chkUseVehicles.Checked = false;
                    chkUseAirVehicles.Checked = false;
                    chkUseJets.Checked = false;
                    chkUnlockAll.Checked = true;
                    SetStatus("Reglas aplicadas: Solo Infanter\u00eda (veh\u00edculos desactivados).", AccentBlue);
                }
            }
            finally
            {
                isUpdatingControls = false;
            }
            UpdateSessionSummary();
        }

        private void ApplyDifficultyPreset(int level)
        {
            isUpdatingControls = true;
            try
            {
                if (useLegacyAimKeys)
                {
                    if (level == 0) { ApplyDifficultyValues(3.5m, 3.0m, 0.15m, 0.90m, 1.50m, 0.30m); SetAllBotDamageControls(0.30m); HighlightPresetButton(btnVeryEasy); }
                    else if (level == 1) { ApplyDifficultyValues(2.5m, 2.0m, 0.30m, 0.60m, 1.00m, 0.45m); SetAllBotDamageControls(0.45m); HighlightPresetButton(btnEasy); }
                    else if (level == 2) { ApplyDifficultyValues(1.3m, 1.0m, 0.55m, 0.35m, 0.60m, 0.70m); SetAllBotDamageControls(0.70m); HighlightPresetButton(btnMedium); }
                    else { ApplyDifficultyValues(0.5m, 0.3m, 0.90m, 0.15m, 0.20m, 1.00m); SetAllBotDamageControls(1.00m); HighlightPresetButton(btnHard); }
                }
                else
                {
                    if (level == 0)
                    {
                        ApplyDifficultyValues(30.0m, 26.0m, 0.15m, 0.90m, 1.50m, 0.30m);
                        SetAllBotDamageControls(0.30m);
                        chkAimForHead.Checked = false;
                        HighlightPresetButton(btnVeryEasy);
                        SetStatus("Dificultad Muy F\u00e1cil: bots muy imprecisos y 30% de da\u00f1o.", ColorVeryEasy);
                    }
                    else if (level == 1)
                    {
                        ApplyDifficultyValues(22.0m, 18.0m, 0.30m, 0.60m, 1.00m, 0.45m);
                        SetAllBotDamageControls(0.45m);
                        chkAimForHead.Checked = false;
                        HighlightPresetButton(btnEasy);
                        SetStatus("Dificultad F\u00e1cil: punter\u00eda amplia y 45% de da\u00f1o.", ColorEasy);
                    }
                    else if (level == 2)
                    {
                        ApplyDifficultyValues(14.0m, 10.0m, 0.55m, 0.35m, 0.60m, 0.70m);
                        SetAllBotDamageControls(0.70m);
                        HighlightPresetButton(btnMedium);
                        SetStatus("Dificultad Media: combate equilibrado con 70% de da\u00f1o.", ColorMedium);
                    }
                    else
                    {
                        ApplyDifficultyValues(5.0m, 3.0m, 0.90m, 0.15m, 0.20m, 1.00m);
                        SetAllBotDamageControls(1.00m);
                        HighlightPresetButton(btnHard);
                        SetStatus("Dificultad Dif\u00edcil: alta precisi\u00f3n y 100% de da\u00f1o.", ColorHard);
                    }
                }
            }
            finally
            {
                isUpdatingControls = false;
            }
            UpdateSessionSummary();
        }

        private void ApplyDifficultyValues(decimal aim, decimal sniperAim, decimal recoil, decimal firstShotDelay, decimal reaction, decimal damage)
        {
            SetNumericClamped(numAim, aim);
            SetNumericClamped(numSniperAim, sniperAim);
            SetNumericClamped(numRecoil, recoil);
            SetNumericClamped(numFirstShotDelay, firstShotDelay);
            SetNumericClamped(numReaction, reaction);
            SetNumericClamped(numDamage, damage);
        }

        private void SetAllPlayerDamageControls(decimal val)
        {
            SetNumericClamped(numPlAssault, val);
            SetNumericClamped(numPlCarbine, val);
            SetNumericClamped(numPlLMG, val);
            SetNumericClamped(numPlPDW, val);
            SetNumericClamped(numPlBoltSniper, val);
            SetNumericClamped(numPlSemiSniper, val);
            SetNumericClamped(numPlShotgun, val);
            SetNumericClamped(numPlPistol, val);
            SetNumericClamped(numPlKnife, val);
            SetNumericClamped(numPlVehicles, val);
        }

        private void SetAllBotDamageControls(decimal val)
        {
            SetNumericClamped(numBotAssault, val);
            SetNumericClamped(numBotCarabine, val);
            SetNumericClamped(numBotLMG, val);
            SetNumericClamped(numBotPDW, val);
            SetNumericClamped(numBotSniper, val);
            SetNumericClamped(numBotShotgun, val);
            SetNumericClamped(numBotPistol, val);
            SetNumericClamped(numBotKnife, val);
            SetNumericClamped(numBotVehicles, val);
        }

        private void SyncBoltSniperCheckboxes()
        {
            bool on = chkBoltOneShot.Checked;
            chkSV98.Enabled = on;
            chkM40A5.Enabled = on;
            chkM98B.Enabled = on;
            chkL96.Enabled = on;
            chkJNG90.Enabled = on;
        }

        private int CountSelectedOneShotSnipers()
        {
            if (!chkBoltOneShot.Checked) return 0;
            int n = 0;
            if (chkSV98.Checked) n++;
            if (chkM40A5.Checked) n++;
            if (chkM98B.Checked) n++;
            if (chkL96.Checked) n++;
            if (chkJNG90.Checked) n++;
            return n;
        }

        private void SyncPresetHighlightFromValues()
        {
            if (useLegacyAimKeys)
            {
                if (IsClose(numAim.Value, 3.5m) && IsClose(numDamage.Value, 0.30m)) { HighlightPresetButton(btnVeryEasy); return; }
                if (IsClose(numAim.Value, 2.5m) && IsClose(numDamage.Value, 0.45m)) { HighlightPresetButton(btnEasy); return; }
                if (IsClose(numAim.Value, 1.3m) && IsClose(numDamage.Value, 0.70m)) { HighlightPresetButton(btnMedium); return; }
                if (IsClose(numAim.Value, 0.5m) && IsClose(numDamage.Value, 1.00m)) { HighlightPresetButton(btnHard); return; }
            }
            else
            {
                if (IsClose(numAim.Value, 30.0m) && IsClose(numFirstShotDelay.Value, 0.90m) && IsClose(numDamage.Value, 0.30m)) { HighlightPresetButton(btnVeryEasy); return; }
                if (IsClose(numAim.Value, 22.0m) && IsClose(numFirstShotDelay.Value, 0.60m) && IsClose(numDamage.Value, 0.45m)) { HighlightPresetButton(btnEasy); return; }
                if (IsClose(numAim.Value, 14.0m) && IsClose(numFirstShotDelay.Value, 0.35m) && IsClose(numDamage.Value, 0.70m)) { HighlightPresetButton(btnMedium); return; }
                if (IsClose(numAim.Value, 5.0m) && IsClose(numFirstShotDelay.Value, 0.15m) && IsClose(numDamage.Value, 1.00m)) { HighlightPresetButton(btnHard); return; }
            }
            HighlightPresetButton(null);
        }

        private void TbBots_ValueChanged(object sender, EventArgs e)
        {
            if (isUpdatingControls) return;
            isUpdatingControls = true;
            numBots.Value = tbBots.Value;
            isUpdatingControls = false;
            UpdateSessionSummary();
        }

        private void NumBots_ValueChanged(object sender, EventArgs e)
        {
            if (isUpdatingControls) return;
            isUpdatingControls = true;
            tbBots.Value = (int)numBots.Value;
            isUpdatingControls = false;
            UpdateSessionSummary();
        }

        private void DifficultyNumber_ValueChanged(object sender, EventArgs e)
        {
            if (isUpdatingControls) return;
            SyncPresetHighlightFromValues();
            UpdateSessionSummary();
        }

        private void NumDamage_ValueChanged(object sender, EventArgs e)
        {
            if (isUpdatingControls) return;
            SetAllBotDamageControls(numDamage.Value);
            SyncPresetHighlightFromValues();
            UpdateSessionSummary();
        }

        private void UpdateHintsAndSummary()
        {
            decimal mult = numTickets.Value / 100m;
            lblTicketsHint.Text = Loc.TF("hint_pts", mult);
            lblTimeHint.Text = numRoundTime.Value == 0 ? Loc.T("hint_nolim") : Loc.TF("hint_time", (int)numRoundTime.Value);

            int vehR = (int)numVehicleRespawn.Value;
            lblVehRespawnHint.Text = vehR < 100 ? Loc.TF("hint_faster", 100.0 / vehR) : (vehR == 100 ? Loc.T("hint_norm") : Loc.T("hint_slower"));

            int plR = (int)numPlayerRespawn.Value;
            lblPlRespawnHint.Text = plR <= 20 ? Loc.T("hint_inst") : (plR < 100 ? Loc.TF("hint_fast", plR) : (plR == 100 ? Loc.T("hint_norm") : Loc.T("hint_slower")));

            UpdateSessionSummary();
        }

        private void UpdateSessionSummary()
        {
            if (lblSessionSummary == null) return;
            MapEntry m = cmbMap.SelectedItem as MapEntry;
            KeyLabelItem md = cmbMode.SelectedItem as KeyLabelItem;
            string mapTxt = m != null ? string.Format("{0} ({1})", m.DisplayName, m.PlayerSize) : "-";
            string modeTxt = md != null ? md.DisplayName : "-";
            string ruleTag = !chkAllowVehicles.Checked ? Loc.T("rule_inf") : (!chkMiniMap.Checked && !chkRegenHealth.Checked ? Loc.T("rule_hc") : Loc.T("rule_norm"));

            lblSessionSummary.Text = Loc.TF(
                "sum_fmt",
                mapTxt,
                modeTxt,
                (int)numTickets.Value,
                (int)numVehicleRespawn.Value,
                (int)numPlayerRespawn.Value,
                ruleTag,
                (int)numBots.Value,
                numDamage.Value,
                chkVehicleZoom.Checked ? (FormatLuaFloat((double)numVehicleZoom.Value) + "x") : "OFF",
                CountSelectedOneShotSnipers(),
                chkAutoCloseServer.Checked ? Loc.T("on_word") : Loc.T("off_word"));
        }

        // ===== CONFIGURACION PORTABLE (CUALQUIER PC) =====

        private void LoadPortableAppConfig()
        {
            Dictionary<string, string> cfg = PortableStorage.ReadIni(PortableStorage.GetConfigFilePath());

            string savedLang = GetDict(cfg, "Language", "");
            if (savedLang == "en" || savedLang == "es" || savedLang == "pt" || savedLang == "de")
            {
                Loc.CurrentLang = savedLang;
            }
            isUpdatingControls = true;
            try
            {
                SelectComboKey(cmbLanguage, Loc.CurrentLang);
                if (cmbLanguage.SelectedIndex < 0) cmbLanguage.SelectedIndex = 0;
            }
            finally
            {
                isUpdatingControls = false;
            }

            string srvDir = GetDict(cfg, "ServerFolder", "");
            if (string.IsNullOrEmpty(srvDir) || !Directory.Exists(srvDir))
            {
                srvDir = PortableStorage.AutoDetectServerFolder();
            }
            txtServerFolder.Text = srvDir;

            string srvExe = GetDict(cfg, "ServerExe", "");
            if (string.IsNullOrEmpty(srvExe) || !File.Exists(srvExe))
            {
                string legacySrv = ReadLegacyTextFile("ruta_servidor.txt");
                if (!string.IsNullOrEmpty(legacySrv) && File.Exists(legacySrv)) srvExe = legacySrv;
                else srvExe = PortableStorage.AutoDetectVuExecutable(true);
            }
            txtServerPath.Text = string.IsNullOrEmpty(srvExe) ? "vu.exe (Browse...)" : srvExe;
            txtServerPath.ForeColor = File.Exists(srvExe) ? TextPrimary : ColorMedium;

            string vuExe = GetDict(cfg, "VuClientExe", "");
            if (string.IsNullOrEmpty(vuExe) || !File.Exists(vuExe))
            {
                string legacyVu = ReadLegacyTextFile("ruta_vu.txt");
                if (!string.IsNullOrEmpty(legacyVu) && File.Exists(legacyVu)) vuExe = legacyVu;
                else vuExe = PortableStorage.AutoDetectVuExecutable(false);
            }
            txtVuPath.Text = string.IsNullOrEmpty(vuExe) ? "vu.exe (Browse...)" : vuExe;
            txtVuPath.ForeColor = File.Exists(vuExe) ? TextPrimary : ColorMedium;

            SetNumericClamped(numGamePort, ParseInt(GetDict(cfg, "GamePort", "25200"), 25200));
            SetNumericClamped(numRconPort, ParseInt(GetDict(cfg, "RconPort", "47200"), 47200));
            string rconPass = GetDict(cfg, "RconPassword", "vulocal123");
            if (!string.IsNullOrEmpty(rconPass)) txtRconPassword.Text = rconPass;

            chkAntiLag.Checked = ParseBool(GetDict(cfg, "AntiLag", "true"), true);
            chkLaunchVu.Checked = ParseBool(GetDict(cfg, "LaunchVu", "true"), true);
            SetNumericClamped(numVuDelay, ParseInt(GetDict(cfg, "VuMaxWaitSec", "45"), 45));
            chkAutoCloseServer.Checked = ParseBool(GetDict(cfg, "AutoCloseServer", "true"), true);
        }

        private void SavePortableAppConfig()
        {
            try
            {
                Dictionary<string, string> cfg = new Dictionary<string, string>();
                cfg["Language"] = Loc.CurrentLang;
                cfg["ServerFolder"] = ServerFolderPath;
                cfg["ServerExe"] = File.Exists(txtServerPath.Text.Trim()) ? txtServerPath.Text.Trim() : "";
                cfg["VuClientExe"] = File.Exists(txtVuPath.Text.Trim()) ? txtVuPath.Text.Trim() : "";
                cfg["GamePort"] = ((int)numGamePort.Value).ToString(CultureInfo.InvariantCulture);
                cfg["RconPort"] = ((int)numRconPort.Value).ToString(CultureInfo.InvariantCulture);
                cfg["RconPassword"] = txtRconPassword.Text.Trim();
                cfg["AntiLag"] = chkAntiLag.Checked ? "true" : "false";
                cfg["LaunchVu"] = chkLaunchVu.Checked ? "true" : "false";
                cfg["VuMaxWaitSec"] = ((int)numVuDelay.Value).ToString(CultureInfo.InvariantCulture);
                cfg["AutoCloseServer"] = chkAutoCloseServer.Checked ? "true" : "false";
                PortableStorage.WriteIni(PortableStorage.GetConfigFilePath(), cfg);
            }
            catch
            {
            }
        }

        private static string ReadLegacyTextFile(string fileName)
        {
            try
            {
                string p = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName);
                if (File.Exists(p)) return File.ReadAllText(p, Utf8NoBom).Trim();
            }
            catch
            {
            }
            return "";
        }

        private void RefreshDiagnostics()
        {
            bool vuOk = File.Exists(txtServerPath.Text.Trim()) || File.Exists(txtVuPath.Text.Trim());
            bool keyOk = File.Exists(Path.Combine(ServerFolderPath, "server.key"));
            bool funBotsOk = File.Exists(BotConfigPath);
            bool tweaksOk = File.Exists(Path.Combine(ServerFolderPath, @"Admin\Mods\user-tweaks\mod.json")) &&
                            File.Exists(UserTweaksConfigPath);

            lblDiagVu.Text = vuOk ? Loc.T("diag_vu_ok") : Loc.T("diag_vu_no");
            lblDiagVu.ForeColor = vuOk ? ColorEasy : ColorHard;

            lblDiagKey.Text = keyOk ? Loc.T("diag_key_ok") : Loc.T("diag_key_no");
            lblDiagKey.ForeColor = keyOk ? ColorEasy : ColorMedium;

            lblDiagFunBots.Text = funBotsOk ? Loc.T("diag_fb_ok") : Loc.T("diag_fb_no");
            lblDiagFunBots.ForeColor = funBotsOk ? ColorEasy : ColorMedium;

            lblDiagUserTweaks.Text = tweaksOk ? Loc.T("diag_ut_ok") : Loc.T("diag_ut_no");
            lblDiagUserTweaks.ForeColor = tweaksOk ? ColorEasy : AccentCyan;

            lblSideFunBots.Text = funBotsOk ? "fun-bots: OK" : "fun-bots: --";
            lblSideFunBots.ForeColor = funBotsOk ? ColorEasy : ColorMedium;
            lblSideTweaks.Text = tweaksOk ? "user-tweaks: OK" : "user-tweaks: Auto";
            lblSideTweaks.ForeColor = tweaksOk ? ColorEasy : AccentCyan;
            lblSideKey.Text = keyOk ? "server.key: OK" : "server.key: --";
            lblSideKey.ForeColor = keyOk ? ColorEasy : ColorMedium;
        }

        private void BtnBrowseServerFolder_Click(object sender, EventArgs e)
        {
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                fbd.Description = "Seleccion\u00e1 la carpeta de instancia del Servidor VU (donde est\u00e1n server.key y la carpeta Admin)";
                if (Directory.Exists(ServerFolderPath)) fbd.SelectedPath = ServerFolderPath;
                if (fbd.ShowDialog(this) == DialogResult.OK)
                {
                    txtServerFolder.Text = fbd.SelectedPath;
                    SavePortableAppConfig();
                    LoadAllServerSettings();
                    RefreshDiagnostics();
                    SetStatus("Carpeta del servidor actualizada.", ColorEasy);
                }
            }
        }

        private void BtnAutoDetectAll_Click(object sender, EventArgs e)
        {
            txtServerFolder.Text = PortableStorage.AutoDetectServerFolder();
            string srv = PortableStorage.AutoDetectVuExecutable(true);
            string cli = PortableStorage.AutoDetectVuExecutable(false);
            if (!string.IsNullOrEmpty(srv)) { txtServerPath.Text = srv; txtServerPath.ForeColor = TextPrimary; }
            if (!string.IsNullOrEmpty(cli)) { txtVuPath.Text = cli; txtVuPath.ForeColor = TextPrimary; }
            SavePortableAppConfig();
            LoadAllServerSettings();
            RefreshDiagnostics();
            SetStatus("Auto-detecci\u00f3n completada para esta PC.", ColorEasy);
        }

        private bool BrowseExecutable(string title, TextBox targetBox)
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = title;
                ofd.Filter = "Ejecutables y accesos directos (*.exe;*.lnk;*.bat;*.cmd)|*.exe;*.lnk;*.bat;*.cmd|Todos (*.*)|*.*";
                ofd.DereferenceLinks = false;
                ofd.CheckFileExists = true;

                string cur = targetBox.Text.Trim();
                if (File.Exists(cur))
                {
                    string d = Path.GetDirectoryName(cur);
                    if (!string.IsNullOrEmpty(d) && Directory.Exists(d)) ofd.InitialDirectory = d;
                }
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    targetBox.Text = ofd.FileName;
                    targetBox.ForeColor = TextPrimary;
                    SavePortableAppConfig();
                    RefreshDiagnostics();
                    SetStatus("Ruta guardada en launcher_config.ini.", ColorEasy);
                    return true;
                }
            }
            return false;
        }

        private void BtnInstallTweaks_Click(object sender, EventArgs e)
        {
            string err;
            if (EmbeddedUserTweaksMod.EnsureInstalled(ServerFolderPath, true, out err))
            {
                EnsureModEnabled("user-tweaks");
                RefreshDiagnostics();
                SetStatus("Mod user-tweaks instalado/reparado correctamente.", ColorEasy);
                MessageBox.Show(this, "El mod user-tweaks (zoom est\u00e1tico centrado + da\u00f1o solo jugador) se instal\u00f3/repar\u00f3 correctamente en:\n\n" + Path.Combine(ServerFolderPath, @"Admin\Mods\user-tweaks"), "Mod instalado", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show(this, "No se pudo instalar user-tweaks:\n\n" + err, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ===== LECTURA Y GUARDADO DE ARCHIVOS DEL SERVIDOR =====

        private void LoadAllServerSettings()
        {
            LoadMapList();
            LoadStartupConfig();
            LoadBotConfig();
            LoadUserTweaksConfig();
            SyncBoltSniperCheckboxes();
            UpdateHintsAndSummary();
        }

        private void LoadMapList()
        {
            if (!File.Exists(MapListPath)) return;
            try
            {
                string[] lines = File.ReadAllLines(MapListPath, Utf8NoBom);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    string[] parts = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2)
                    {
                        isUpdatingControls = true;
                        try
                        {
                            SelectMapByCode(parts[0]);
                            RefreshModesForSelectedMap(parts[1]);
                            SelectComboKey(cmbMode, parts[1]);
                        }
                        finally
                        {
                            isUpdatingControls = false;
                        }
                        break;
                    }
                }
            }
            catch
            {
            }
        }

        private void LoadStartupConfig()
        {
            if (!File.Exists(StartupPath))
            {
                txtServerName.Text = "MiServerBF3";
                return;
            }

            try
            {
                string content = File.ReadAllText(StartupPath, Utf8NoBom);
                Match quoted = Regex.Match(content, @"^[ \t]*vars\.serverName[ \t]+""([^""]*)""", RegexOptions.Multiline | RegexOptions.IgnoreCase);
                if (quoted.Success) txtServerName.Text = quoted.Groups[1].Value;
                else
                {
                    Match unq = Regex.Match(content, @"^[ \t]*vars\.serverName[ \t]+([^\r\n]+)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
                    if (unq.Success) txtServerName.Text = unq.Groups[1].Value.Trim();
                }

                Match passM = Regex.Match(content, @"^[ \t]*admin\.password[ \t]+""?([^""\r\n]+)""?", RegexOptions.Multiline | RegexOptions.IgnoreCase);
                if (passM.Success && passM.Groups[1].Value.Trim().Length > 0)
                {
                    txtRconPassword.Text = passM.Groups[1].Value.Trim();
                }

                int iv;
                if (TryReadStartupInt(content, "vars.bulletDamage", out iv)) SetNumericClamped(numGlobalBullet, iv);
                if (TryReadStartupInt(content, "vars.gameModeCounter", out iv)) SetNumericClamped(numTickets, iv);
                if (TryReadStartupInt(content, "vars.roundTimeLimit", out iv)) SetNumericClamped(numRoundTime, iv);
                if (TryReadStartupInt(content, "vars.vehicleSpawnDelay", out iv)) SetNumericClamped(numVehicleRespawn, iv);
                if (TryReadStartupInt(content, "vars.playerRespawnTime", out iv)) SetNumericClamped(numPlayerRespawn, iv);

                bool bv;
                if (TryReadStartupBool(content, "vars.regenerateHealth", out bv)) chkRegenHealth.Checked = bv;
                if (TryReadStartupBool(content, "vars.killCam", out bv)) chkKillCam.Checked = bv;
                if (TryReadStartupBool(content, "vars.miniMap", out bv)) chkMiniMap.Checked = bv;
                if (TryReadStartupBool(content, "vars.friendlyFire", out bv)) chkFriendlyFire.Checked = bv;
                if (TryReadStartupBool(content, "vars.vehicleSpawnAllowed", out bv)) chkAllowVehicles.Checked = bv;

                Match ul = Regex.Match(content, @"^[ \t]*vars\.unlockMode[ \t]+([^\r\n]+)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
                if (ul.Success) chkUnlockAll.Checked = string.Equals(ul.Groups[1].Value.Trim(), "all", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
            }
        }

        private void LoadBotConfig()
        {
            isUpdatingControls = true;
            try
            {
                if (!File.Exists(BotConfigPath))
                {
                    useLegacyAimKeys = false;
                    UpdateAimKeyLabels();
                    int rec = PortableStorage.GetHardwareRecommendedBots(64);
                    tbBots.Value = rec;
                    numBots.Value = rec;
                    ApplyDifficultyValues(22.0m, 18.0m, 0.30m, 0.60m, 1.00m, 0.45m);
                    SetAllBotDamageControls(0.45m);
                    HighlightPresetButton(btnEasy);
                    return;
                }

                string content = File.ReadAllText(BotConfigPath, Utf8NoBom);
                bool hasAimError = Regex.IsMatch(content, @"^[ \t]*BotAimError[ \t]*=", RegexOptions.Multiline);
                bool hasAimWorsening = Regex.IsMatch(content, @"^[ \t]*BotAimWorsening[ \t]*=", RegexOptions.Multiline);
                useLegacyAimKeys = hasAimWorsening && !hasAimError;
                UpdateAimKeyLabels();

                double d;
                if (TryReadLuaNumber(content, "InitNumberOfBots", out d))
                {
                    int c = Math.Max(0, Math.Min(63, (int)Math.Round(d)));
                    tbBots.Value = c;
                    numBots.Value = c;
                }

                bool b;
                if (TryReadLuaBool(content, "SpawnInBothTeams", out b)) chkSpawnBothTeams.Checked = b;
                if (TryReadLuaBool(content, "AimForHead", out b)) chkAimForHead.Checked = b;
                if (TryReadLuaBool(content, "IgnorePermissions", out b)) chkIgnorePermissions.Checked = b;
                else chkIgnorePermissions.Checked = true;
                if (TryReadLuaBool(content, "UseVehicles", out b)) chkUseVehicles.Checked = b;
                if (TryReadLuaBool(content, "UseAirVehicles", out b)) chkUseAirVehicles.Checked = b;
                if (TryReadLuaBool(content, "UseJets", out b)) chkUseJets.Checked = b;
                if (TryReadLuaBool(content, "BotsRevive", out b)) chkBotsRevive.Checked = b;
                if (TryReadLuaBool(content, "BotsThrowGrenades", out b)) chkBotsGrenades.Checked = b;
                if (TryReadLuaBool(content, "BotsDeploy", out b)) chkBotsDeploy.Checked = b;

                string enumVal;
                if (TryReadLuaEnum(content, "BotKit", out enumVal)) SelectComboKey(cmbBotKit, enumVal);
                if (TryReadLuaEnum(content, "BotWeapon", out enumVal)) SelectComboKey(cmbBotWeapon, enumVal);
                if (TryReadLuaEnum(content, "AssaultWeaponSet", out enumVal)) SelectComboKey(cmbBotWeaponSet, enumVal);

                string aimKey = useLegacyAimKeys ? "BotAimWorsening" : "BotAimError";
                string sniperKey = useLegacyAimKeys ? "BotSniperAimWorsening" : "BotSniperAimError";
                if (TryReadLuaNumber(content, aimKey, out d)) SetNumericClamped(numAim, (decimal)d);
                if (TryReadLuaNumber(content, sniperKey, out d)) SetNumericClamped(numSniperAim, (decimal)d);
                if (TryReadLuaNumber(content, "BotRecoilControlBest", out d)) SetNumericClamped(numRecoil, (decimal)d);
                else SetNumericClamped(numRecoil, 0.30m);
                if (TryReadLuaNumber(content, "BotFirstShotDelay", out d)) SetNumericClamped(numFirstShotDelay, (decimal)d);
                else SetNumericClamped(numFirstShotDelay, 0.60m);
                if (TryReadLuaNumber(content, "ReactionTime", out d)) SetNumericClamped(numReaction, (decimal)d);

                decimal baseDmg = ReadClampedDecimal(content, "DamageFactorAssault", 0.45m, 0m, 2m);
                SetNumericClamped(numBotAssault, baseDmg);
                SetNumericClamped(numBotCarabine, ReadClampedDecimal(content, "DamageFactorCarabine", baseDmg, 0m, 2m));
                SetNumericClamped(numBotLMG, ReadClampedDecimal(content, "DamageFactorLMG", baseDmg, 0m, 2m));
                SetNumericClamped(numBotPDW, ReadClampedDecimal(content, "DamageFactorPDW", baseDmg, 0m, 2m));
                SetNumericClamped(numBotSniper, ReadClampedDecimal(content, "DamageFactorSniper", baseDmg, 0m, 2m));
                SetNumericClamped(numBotShotgun, ReadClampedDecimal(content, "DamageFactorShotgun", baseDmg, 0m, 2m));
                SetNumericClamped(numBotPistol, ReadClampedDecimal(content, "DamageFactorPistol", baseDmg, 0m, 2m));
                SetNumericClamped(numBotKnife, ReadClampedDecimal(content, "DamageFactorKnife", baseDmg, 0m, 2m));
                SetNumericClamped(numBotVehicles, ReadClampedDecimal(content, "DamageFactorVehicles", baseDmg, 0m, 2m));
                SetNumericClamped(numDamage, baseDmg);

                SyncPresetHighlightFromValues();
            }
            catch
            {
            }
            finally
            {
                isUpdatingControls = false;
            }
        }

        private void LoadUserTweaksConfig()
        {
            if (!File.Exists(UserTweaksConfigPath)) return;
            isUpdatingControls = true;
            try
            {
                string content = File.ReadAllText(UserTweaksConfigPath, Utf8NoBom);
                bool b;
                if (TryReadLuaBool(content, "BoltSniperOneShot", out b)) chkBoltOneShot.Checked = b;
                if (TryReadLuaBool(content, "OneShotSV98", out b)) chkSV98.Checked = b;
                if (TryReadLuaBool(content, "OneShotM40A5", out b)) chkM40A5.Checked = b;
                if (TryReadLuaBool(content, "OneShotM98B", out b)) chkM98B.Checked = b;
                if (TryReadLuaBool(content, "OneShotL96", out b)) chkL96.Checked = b;
                if (TryReadLuaBool(content, "OneShotJNG90", out b)) chkJNG90.Checked = b;

                SetNumericClamped(numPlAssault, ReadClampedDecimal(content, "PlayerDamageAssault", 1.00m, 0.2m, 5m));
                SetNumericClamped(numPlCarbine, ReadClampedDecimal(content, "PlayerDamageCarbine", 1.00m, 0.2m, 5m));
                SetNumericClamped(numPlLMG, ReadClampedDecimal(content, "PlayerDamageLMG", 1.00m, 0.2m, 5m));
                SetNumericClamped(numPlPDW, ReadClampedDecimal(content, "PlayerDamagePDW", 1.00m, 0.2m, 5m));
                SetNumericClamped(numPlBoltSniper, ReadClampedDecimal(content, "PlayerDamageBoltSniper", 1.00m, 0.2m, 5m));
                SetNumericClamped(numPlSemiSniper, ReadClampedDecimal(content, "PlayerDamageSemiSniper", 1.00m, 0.2m, 5m));
                SetNumericClamped(numPlShotgun, ReadClampedDecimal(content, "PlayerDamageShotgun", 1.00m, 0.2m, 5m));
                SetNumericClamped(numPlPistol, ReadClampedDecimal(content, "PlayerDamagePistol", 1.00m, 0.2m, 5m));
                SetNumericClamped(numPlKnife, ReadClampedDecimal(content, "PlayerDamageKnife", 1.00m, 0.2m, 5m));
                SetNumericClamped(numPlVehicles, ReadClampedDecimal(content, "PlayerDamageVehicles", 1.00m, 0.2m, 5m));

                if (TryReadLuaBool(content, "EnableVehicleZoom", out b))
                {
                    chkVehicleZoom.Checked = b;
                    numVehicleZoom.Enabled = b;
                }
                double z;
                if (TryReadLuaNumber(content, "VehicleZoomFactor", out z)) SetNumericClamped(numVehicleZoom, (decimal)z);
            }
            catch
            {
            }
            finally
            {
                isUpdatingControls = false;
            }
        }

        private void UpdateAimKeyLabels()
        {
            lblAim.Text = useLegacyAimKeys ? "BotAimWorsening:" : Loc.T("p1_aim");
            lblSniperAim.Text = useLegacyAimKeys ? "SniperWorsening:" : Loc.T("p1_sniper");
        }

        private bool SaveConfiguration(bool showConfirmationDialog)
        {
            ValidateChildren();
            SavePortableAppConfig();

            MapEntry selectedMap = cmbMap.SelectedItem as MapEntry;
            KeyLabelItem selectedMode = cmbMode.SelectedItem as KeyLabelItem;
            if (selectedMap == null || selectedMode == null)
            {
                MessageBox.Show(this, "Seleccion\u00e1 un mapa y un modo de juego v\u00e1lidos.", "Datos incompletos", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            if (string.IsNullOrEmpty(ServerFolderPath))
            {
                MessageBox.Show(this, "Configur\u00e1 primero la carpeta del servidor en la pesta\u00f1a 'Rutas y Sistema'.", "Carpeta del servidor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                SelectPage(5);
                return false;
            }

            try
            {
                string adminDir = Path.Combine(ServerFolderPath, "Admin");
                Directory.CreateDirectory(adminDir);

                // 1. MapList.txt
                string mapLine = string.Format(CultureInfo.InvariantCulture, "{0} {1} 1", selectedMap.Code, selectedMode.Key);
                File.WriteAllText(MapListPath, mapLine + Environment.NewLine, Utf8NoBom);

                // 2. Auto-instalar / asegurar user-tweaks en cualquier PC
                string modErr;
                EmbeddedUserTweaksMod.EnsureInstalled(ServerFolderPath, false, out modErr);
                SaveUserTweaksConfig();
                EnsureModEnabled("user-tweaks");

                // 3. fun-bots Config.lua + mod.db (si fun-bots esta instalado)
                string dbError = null;
                bool dbSynced = true;
                bool hasFunBots = File.Exists(BotConfigPath);
                if (hasFunBots)
                {
                    EnsureModEnabled("fun-bots");
                    string luaContent = File.ReadAllText(BotConfigPath, Utf8NoBom);

                    bool hasAimError = Regex.IsMatch(luaContent, @"^[ \t]*BotAimError[ \t]*=", RegexOptions.Multiline);
                    bool hasAimWorsening = Regex.IsMatch(luaContent, @"^[ \t]*BotAimWorsening[ \t]*=", RegexOptions.Multiline);
                    useLegacyAimKeys = hasAimWorsening && !hasAimError;
                    UpdateAimKeyLabels();

                    string aimKey = useLegacyAimKeys ? "BotAimWorsening" : "BotAimError";
                    string sniperKey = useLegacyAimKeys ? "BotSniperAimWorsening" : "BotSniperAimError";
                    string supportKey = useLegacyAimKeys ? "BotSupportAimWorsening" : "BotSupportAimError";

                    double aimVal = (double)numAim.Value;
                    double sniperVal = (double)numSniperAim.Value;
                    double recoilBest = (double)numRecoil.Value;
                    double recoilWorst = Math.Max(0.0, Math.Round(recoilBest - 0.25, 2));
                    double supportAim = useLegacyAimKeys ? aimVal : Math.Min(50.0, Math.Round(aimVal * 1.2, 1));

                    double aimSpread, vehicleAim, vehicleAaAim, vehiclePlaneAim;
                    int fovShooting, maxShootDist, maxShootDistSniper;
                    ComputeDerivedAiParams(aimVal, out aimSpread, out vehicleAim, out vehicleAaAim, out vehiclePlaneAim, out fovShooting, out maxShootDist, out maxShootDistSniper);

                    int dummy;
                    luaContent = ReplaceLuaNumber(luaContent, "InitNumberOfBots", ((int)numBots.Value).ToString(CultureInfo.InvariantCulture), out dummy);
                    luaContent = ReplaceLuaBool(luaContent, "SpawnInBothTeams", chkSpawnBothTeams.Checked, out dummy);
                    luaContent = ReplaceLuaBool(luaContent, "AimForHead", chkAimForHead.Checked, out dummy);
                    luaContent = ReplaceLuaBool(luaContent, "AimForHeadSniper", chkAimForHead.Checked, out dummy);
                    luaContent = ReplaceLuaBool(luaContent, "AimForHeadSupport", chkAimForHead.Checked, out dummy);

                    bool allowVehGlobal = chkAllowVehicles.Checked;
                    luaContent = ReplaceLuaBool(luaContent, "UseVehicles", allowVehGlobal && chkUseVehicles.Checked, out dummy);
                    luaContent = ReplaceLuaBool(luaContent, "UseAirVehicles", allowVehGlobal && chkUseAirVehicles.Checked, out dummy);
                    luaContent = ReplaceLuaBool(luaContent, "UseJets", allowVehGlobal && chkUseJets.Checked, out dummy);

                    luaContent = ReplaceLuaBool(luaContent, "BotsRevive", chkBotsRevive.Checked, out dummy);
                    luaContent = ReplaceLuaBool(luaContent, "BotsReviveBots", chkBotsRevive.Checked, out dummy);
                    luaContent = ReplaceLuaBool(luaContent, "BotsThrowGrenades", chkBotsGrenades.Checked, out dummy);
                    luaContent = ReplaceLuaBool(luaContent, "BotsDeploy", chkBotsDeploy.Checked, out dummy);

                    KeyLabelItem kitItem = cmbBotKit.SelectedItem as KeyLabelItem;
                    if (kitItem != null) luaContent = ReplaceLuaEnum(luaContent, "BotKit", kitItem.Key);
                    KeyLabelItem weapItem = cmbBotWeapon.SelectedItem as KeyLabelItem;
                    if (weapItem != null) luaContent = ReplaceLuaEnum(luaContent, "BotWeapon", weapItem.Key);
                    KeyLabelItem setItem = cmbBotWeaponSet.SelectedItem as KeyLabelItem;
                    if (setItem != null)
                    {
                        luaContent = ReplaceLuaEnum(luaContent, "AssaultWeaponSet", setItem.Key);
                        luaContent = ReplaceLuaEnum(luaContent, "EngineerWeaponSet", setItem.Key);
                        luaContent = ReplaceLuaEnum(luaContent, "SupportWeaponSet", setItem.Key);
                        luaContent = ReplaceLuaEnum(luaContent, "ReconWeaponSet", setItem.Key);
                    }

                    luaContent = ReplaceLuaBool(luaContent, "IgnorePermissions", chkIgnorePermissions.Checked, out dummy);
                    luaContent = ReplaceLuaBool(luaContent, "DisableUserInterface", false, out dummy);
                    luaContent = ReplaceLuaBool(luaContent, "AllowCommForAll", true, out dummy);
                    luaContent = ReplaceLuaBool(luaContent, "DisableChatCommands", false, out dummy);
                    luaContent = ReplaceLuaString(luaContent, "Language", Loc.GetFunBotsLanguageCode(), out dummy);

                    luaContent = ReplaceLuaNumber(luaContent, aimKey, FormatLuaFloat(aimVal), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, sniperKey, FormatLuaFloat(sniperVal), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, supportKey, FormatLuaFloat(supportAim), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "BotAimErrorSpread", FormatLuaFloat(aimSpread), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "BotRecoilControlBest", FormatLuaFloat(recoilBest), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "BotRecoilControlWorst", FormatLuaFloat(recoilWorst), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "BotFirstShotDelay", FormatLuaFloat((double)numFirstShotDelay.Value), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "ReactionTime", FormatLuaFloat((double)numReaction.Value), out dummy);

                    luaContent = ReplaceLuaNumber(luaContent, "DamageFactorAssault", FormatLuaFloat((double)numBotAssault.Value), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "DamageFactorCarabine", FormatLuaFloat((double)numBotCarabine.Value), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "DamageFactorLMG", FormatLuaFloat((double)numBotLMG.Value), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "DamageFactorPDW", FormatLuaFloat((double)numBotPDW.Value), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "DamageFactorSniper", FormatLuaFloat((double)numBotSniper.Value), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "DamageFactorShotgun", FormatLuaFloat((double)numBotShotgun.Value), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "DamageFactorPistol", FormatLuaFloat((double)numBotPistol.Value), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "DamageFactorKnife", FormatLuaFloat((double)numBotKnife.Value), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "DamageFactorVehicles", FormatLuaFloat((double)numBotVehicles.Value), out dummy);

                    luaContent = ReplaceLuaNumber(luaContent, "VehicleAimError", FormatLuaFloat(vehicleAim), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "VehicleAAAimError", FormatLuaFloat(vehicleAaAim), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "VehicleGunshipAimError", FormatLuaFloat(vehicleAim), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "VehicleChopperAimError", FormatLuaFloat(vehicleAaAim), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "VehiclePlaneAimError", FormatLuaFloat(vehiclePlaneAim), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "FovForShooting", fovShooting.ToString(CultureInfo.InvariantCulture), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "MaxShootDistance", maxShootDist.ToString(CultureInfo.InvariantCulture), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "MaxShootDistanceSniper", maxShootDistSniper.ToString(CultureInfo.InvariantCulture), out dummy);
                    luaContent = ReplaceLuaNumber(luaContent, "NodesPerCycle", (chkAntiLag.Checked ? 512 : 2048).ToString(CultureInfo.InvariantCulture), out dummy);

                    File.WriteAllText(BotConfigPath, luaContent, Utf8NoBom);
                    dbSynced = NativeSqlite.ClearFunBotsSettingsCache(BotDbPath, out dbError);
                }

                // 4. Startup.txt (crea si no existe en una PC nueva)
                string startupContent = File.Exists(StartupPath) ? File.ReadAllText(StartupPath, Utf8NoBom) : "";
                string serverName = txtServerName.Text.Replace("\"", "").Trim();
                if (serverName.Length == 0) serverName = "BF3 VU Local Server";
                startupContent = UpsertStartupVar(startupContent, "vars.serverName", "\"" + serverName + "\"");

                string rconPwd = txtRconPassword.Text.Replace("\"", "").Trim();
                if (rconPwd.Length > 0)
                {
                    startupContent = UpsertStartupVar(startupContent, "admin.password", "\"" + rconPwd + "\"");
                }

                startupContent = UpsertStartupVar(startupContent, "vars.gameModeCounter", ((int)numTickets.Value).ToString(CultureInfo.InvariantCulture));
                startupContent = UpsertStartupVar(startupContent, "vars.roundTimeLimit", ((int)numRoundTime.Value).ToString(CultureInfo.InvariantCulture));
                startupContent = UpsertStartupVar(startupContent, "vars.vehicleSpawnDelay", ((int)numVehicleRespawn.Value).ToString(CultureInfo.InvariantCulture));
                startupContent = UpsertStartupVar(startupContent, "vars.playerRespawnTime", ((int)numPlayerRespawn.Value).ToString(CultureInfo.InvariantCulture));
                startupContent = UpsertStartupVar(startupContent, "vars.bulletDamage", ((int)numGlobalBullet.Value).ToString(CultureInfo.InvariantCulture));
                startupContent = UpsertStartupVar(startupContent, "vars.regenerateHealth", chkRegenHealth.Checked ? "true" : "false");
                startupContent = UpsertStartupVar(startupContent, "vars.killCam", chkKillCam.Checked ? "true" : "false");
                startupContent = UpsertStartupVar(startupContent, "vars.miniMap", chkMiniMap.Checked ? "true" : "false");
                startupContent = UpsertStartupVar(startupContent, "vars.friendlyFire", chkFriendlyFire.Checked ? "true" : "false");
                startupContent = UpsertStartupVar(startupContent, "vars.vehicleSpawnAllowed", chkAllowVehicles.Checked ? "true" : "false");
                startupContent = UpsertStartupVar(startupContent, "vars.unlockMode", chkUnlockAll.Checked ? "all" : "none");
                startupContent = UpsertStartupVar(startupContent, "vars.idleTimeout", "0");
                startupContent = UpsertStartupVar(startupContent, "vars.roundStartPlayerCount", "1");
                startupContent = UpsertStartupVar(startupContent, "vars.autoBalance", "false");
                File.WriteAllText(StartupPath, startupContent, Utf8NoBom);

                RefreshDiagnostics();
                UpdateSessionSummary();

                string syncMsg = !hasFunBots ? "No fun-bots" : (dbSynced ? "F12 OK" : ("mod.db: " + dbError));
                SetStatus(Loc.TF("saved_ok", mapLine, (int)numTickets.Value, (int)numVehicleRespawn.Value, (int)numPlayerRespawn.Value, syncMsg), dbSynced ? ColorEasy : ColorMedium);

                if (showConfirmationDialog)
                {
                    MessageBox.Show(
                        this,
                        Loc.TF(
                            "saved_body",
                            mapLine, (int)numTickets.Value, (int)numVehicleRespawn.Value, (int)numPlayerRespawn.Value,
                            (int)numBots.Value, chkVehicleZoom.Checked ? (FormatLuaFloat((double)numVehicleZoom.Value) + "x") : "OFF",
                            CountSelectedOneShotSnipers(), syncMsg),
                        Loc.T("saved_title"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                return true;
            }
            catch (Exception ex)
            {
                SetStatus("Error al guardar configuraci\u00f3n.", ColorHard);
                MessageBox.Show(this, "Ocurri\u00f3 un error al guardar:\n\n" + ex.Message, "Error de guardado", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        private void ComputeDerivedAiParams(double aimVal, out double aimSpread, out double vehicleAim, out double vehicleAaAim, out double vehiclePlaneAim, out int fovShooting, out int maxShootDist, out int maxShootDistSniper)
        {
            if (useLegacyAimKeys)
            {
                aimSpread = 0.30;
                vehicleAim = Math.Min(50.0, Math.Round(aimVal * 4.0, 1));
                vehicleAaAim = vehicleAim;
                vehiclePlaneAim = vehicleAim;
                fovShooting = aimVal >= 2.2 ? 110 : (aimVal >= 1.2 ? 140 : 165);
                maxShootDist = aimVal >= 2.2 ? 50 : (aimVal >= 1.2 ? 70 : 90);
                maxShootDistSniper = aimVal >= 2.2 ? 110 : (aimVal >= 1.2 ? 150 : 200);
            }
            else if (aimVal >= 26.0)
            {
                aimSpread = 0.20; vehicleAim = 22.0; vehicleAaAim = 24.0; vehiclePlaneAim = 18.0;
                fovShooting = 95; maxShootDist = 45; maxShootDistSniper = 95;
            }
            else if (aimVal >= 18.0)
            {
                aimSpread = 0.25; vehicleAim = 15.0; vehicleAaAim = 16.0; vehiclePlaneAim = 12.0;
                fovShooting = 115; maxShootDist = 55; maxShootDistSniper = 120;
            }
            else if (aimVal >= 10.0)
            {
                aimSpread = 0.40; vehicleAim = 8.0; vehicleAaAim = 9.0; vehiclePlaneAim = 5.0;
                fovShooting = 140; maxShootDist = 70; maxShootDistSniper = 150;
            }
            else
            {
                aimSpread = 0.50; vehicleAim = 3.0; vehicleAaAim = 4.0; vehiclePlaneAim = 1.0;
                fovShooting = 165; maxShootDist = 90; maxShootDistSniper = 200;
            }
        }

        private void SaveUserTweaksConfig()
        {
            string dir = Path.GetDirectoryName(UserTweaksConfigPath);
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("-- Configuracion gestionada por BF3 VU Server Studio");
            sb.AppendLine("UserTweaksConfig = {");
            sb.AppendLine("\tBoltSniperOneShot = " + (chkBoltOneShot.Checked ? "true" : "false") + ",");
            sb.AppendLine("\tOneShotSV98 = " + (chkSV98.Checked ? "true" : "false") + ",");
            sb.AppendLine("\tOneShotM40A5 = " + (chkM40A5.Checked ? "true" : "false") + ",");
            sb.AppendLine("\tOneShotM98B = " + (chkM98B.Checked ? "true" : "false") + ",");
            sb.AppendLine("\tOneShotL96 = " + (chkL96.Checked ? "true" : "false") + ",");
            sb.AppendLine("\tOneShotJNG90 = " + (chkJNG90.Checked ? "true" : "false") + ",");
            sb.AppendLine("\tPlayerDamageAssault = " + FormatLuaFloat((double)numPlAssault.Value) + ",");
            sb.AppendLine("\tPlayerDamageCarbine = " + FormatLuaFloat((double)numPlCarbine.Value) + ",");
            sb.AppendLine("\tPlayerDamageLMG = " + FormatLuaFloat((double)numPlLMG.Value) + ",");
            sb.AppendLine("\tPlayerDamagePDW = " + FormatLuaFloat((double)numPlPDW.Value) + ",");
            sb.AppendLine("\tPlayerDamageBoltSniper = " + FormatLuaFloat((double)numPlBoltSniper.Value) + ",");
            sb.AppendLine("\tPlayerDamageSemiSniper = " + FormatLuaFloat((double)numPlSemiSniper.Value) + ",");
            sb.AppendLine("\tPlayerDamageShotgun = " + FormatLuaFloat((double)numPlShotgun.Value) + ",");
            sb.AppendLine("\tPlayerDamagePistol = " + FormatLuaFloat((double)numPlPistol.Value) + ",");
            sb.AppendLine("\tPlayerDamageKnife = " + FormatLuaFloat((double)numPlKnife.Value) + ",");
            sb.AppendLine("\tPlayerDamageVehicles = " + FormatLuaFloat((double)numPlVehicles.Value) + ",");
            sb.AppendLine("\tEnableVehicleZoom = " + (chkVehicleZoom.Checked ? "true" : "false") + ",");
            sb.AppendLine("\tVehicleZoomFactor = " + FormatLuaFloat((double)numVehicleZoom.Value) + ",");
            sb.AppendLine("}");

            File.WriteAllText(UserTweaksConfigPath, sb.ToString(), Utf8NoBom);
        }

        private void EnsureModEnabled(string modName)
        {
            List<string> result = new List<string>();
            bool found = false;

            if (File.Exists(ModListPath))
            {
                string[] lines = File.ReadAllLines(ModListPath, Utf8NoBom);
                for (int i = 0; i < lines.Length; i++)
                {
                    string t = lines[i].Trim();
                    if (t.Length == 0) continue;
                    result.Add(t);
                    if (string.Equals(t, modName, StringComparison.OrdinalIgnoreCase)) found = true;
                }
            }

            if (!found)
            {
                result.Add(modName);
                File.WriteAllText(ModListPath, string.Join(Environment.NewLine, result.ToArray()) + Environment.NewLine, Utf8NoBom);
            }
        }

        // ===== PERFILES GUARDADOS (1 CLIC) =====

        private void RefreshProfilesList()
        {
            string dir = PortableStorage.GetProfilesDirectory();
            string prevQuick = cmbQuickProfile.SelectedItem != null ? cmbQuickProfile.SelectedItem.ToString() : null;

            isUpdatingControls = true;
            try
            {
                lstProfiles.Items.Clear();
                cmbQuickProfile.Items.Clear();
                cmbQuickProfile.Items.Add(Loc.T("prof_custom"));

                if (Directory.Exists(dir))
                {
                    string[] files = Directory.GetFiles(dir, "*.ini");
                    Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < files.Length; i++)
                    {
                        string name = Path.GetFileNameWithoutExtension(files[i]);
                        lstProfiles.Items.Add(name);
                        cmbQuickProfile.Items.Add(name);
                    }
                }

                int idx = 0;
                if (!string.IsNullOrEmpty(prevQuick))
                {
                    int found = cmbQuickProfile.FindStringExact(prevQuick);
                    if (found >= 0) idx = found;
                }
                cmbQuickProfile.SelectedIndex = idx;
            }
            finally
            {
                isUpdatingControls = false;
            }
        }

        private void CmbQuickProfile_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (isUpdatingControls || cmbQuickProfile.SelectedIndex <= 0) return;
            string name = cmbQuickProfile.SelectedItem.ToString();
            LoadProfileByName(name);
        }

        private void LoadSelectedProfileFromList()
        {
            if (lstProfiles.SelectedItem == null)
            {
                MessageBox.Show(this, "Seleccion\u00e1 un perfil de la lista.", "Perfiles", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            LoadProfileByName(lstProfiles.SelectedItem.ToString());
        }

        private void BtnSaveProfile_Click(object sender, EventArgs e)
        {
            string rawName = txtProfileName.Text.Trim();
            string safeName = SanitizeProfileName(rawName);
            if (safeName.Length == 0)
            {
                MessageBox.Show(this, "Escrib\u00ed un nombre v\u00e1lido para el perfil (ej: Blindados_64).", "Nombre inv\u00e1lido", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            Dictionary<string, string> p = CaptureCurrentProfileData();
            string path = Path.Combine(PortableStorage.GetProfilesDirectory(), safeName + ".ini");
            PortableStorage.WriteIni(path, p);
            RefreshProfilesList();
            isUpdatingControls = true;
            try
            {
                int qi = cmbQuickProfile.FindStringExact(safeName);
                if (qi >= 0) cmbQuickProfile.SelectedIndex = qi;
                int li = lstProfiles.FindStringExact(safeName);
                if (li >= 0) lstProfiles.SelectedIndex = li;
            }
            finally
            {
                isUpdatingControls = false;
            }
            SetStatus("Perfil guardado: " + safeName, ColorEasy);
        }

        private void BtnDeleteProfile_Click(object sender, EventArgs e)
        {
            if (lstProfiles.SelectedItem == null) return;
            string name = lstProfiles.SelectedItem.ToString();
            if (MessageBox.Show(this, "\u00bfEliminar el perfil '" + name + "'?", "Eliminar perfil", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            string path = Path.Combine(PortableStorage.GetProfilesDirectory(), name + ".ini");
            try
            {
                if (File.Exists(path)) File.Delete(path);
                RefreshProfilesList();
                SetStatus("Perfil eliminado: " + name, ColorMedium);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "No se pudo eliminar:\n" + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void LoadProfileByName(string name)
        {
            string path = Path.Combine(PortableStorage.GetProfilesDirectory(), name + ".ini");
            if (!File.Exists(path)) return;
            Dictionary<string, string> p = PortableStorage.ReadIni(path);
            ApplyProfileData(p);
            isUpdatingControls = true;
            try
            {
                int qi = cmbQuickProfile.FindStringExact(name);
                if (qi >= 0) cmbQuickProfile.SelectedIndex = qi;
            }
            finally
            {
                isUpdatingControls = false;
            }
            SetStatus("Perfil cargado: " + name + " (hac\u00e9 clic en Guardar o Iniciar para aplicar).", AccentCyan);
        }

        private Dictionary<string, string> CaptureCurrentProfileData()
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            MapEntry m = cmbMap.SelectedItem as MapEntry;
            KeyLabelItem md = cmbMode.SelectedItem as KeyLabelItem;
            KeyLabelItem kit = cmbBotKit.SelectedItem as KeyLabelItem;
            KeyLabelItem weap = cmbBotWeapon.SelectedItem as KeyLabelItem;
            KeyLabelItem wset = cmbBotWeaponSet.SelectedItem as KeyLabelItem;

            d["Map"] = m != null ? m.Code : "XP3_Shield";
            d["Mode"] = md != null ? md.Key : "ConquestLarge0";
            d["Tickets"] = ((int)numTickets.Value).ToString(CultureInfo.InvariantCulture);
            d["RoundTime"] = ((int)numRoundTime.Value).ToString(CultureInfo.InvariantCulture);
            d["VehicleRespawn"] = ((int)numVehicleRespawn.Value).ToString(CultureInfo.InvariantCulture);
            d["PlayerRespawn"] = ((int)numPlayerRespawn.Value).ToString(CultureInfo.InvariantCulture);
            d["RegenHealth"] = chkRegenHealth.Checked ? "true" : "false";
            d["KillCam"] = chkKillCam.Checked ? "true" : "false";
            d["MiniMap"] = chkMiniMap.Checked ? "true" : "false";
            d["FriendlyFire"] = chkFriendlyFire.Checked ? "true" : "false";
            d["AllowVehicles"] = chkAllowVehicles.Checked ? "true" : "false";
            d["UnlockAll"] = chkUnlockAll.Checked ? "true" : "false";
            d["VehicleZoom"] = chkVehicleZoom.Checked ? "true" : "false";
            d["VehicleZoomFactor"] = FormatLuaFloat((double)numVehicleZoom.Value);

            d["Bots"] = ((int)numBots.Value).ToString(CultureInfo.InvariantCulture);
            d["SpawnBothTeams"] = chkSpawnBothTeams.Checked ? "true" : "false";
            d["AimForHead"] = chkAimForHead.Checked ? "true" : "false";
            d["IgnorePermissions"] = chkIgnorePermissions.Checked ? "true" : "false";
            d["UseVehicles"] = chkUseVehicles.Checked ? "true" : "false";
            d["UseAirVehicles"] = chkUseAirVehicles.Checked ? "true" : "false";
            d["UseJets"] = chkUseJets.Checked ? "true" : "false";
            d["BotKit"] = kit != null ? kit.Key : "BotKits.RANDOM_KIT";
            d["BotWeapon"] = weap != null ? weap.Key : "BotWeapons.Auto";
            d["BotWeaponSet"] = wset != null ? wset.Key : "WeaponSets.Custom";
            d["BotsRevive"] = chkBotsRevive.Checked ? "true" : "false";
            d["BotsGrenades"] = chkBotsGrenades.Checked ? "true" : "false";
            d["BotsDeploy"] = chkBotsDeploy.Checked ? "true" : "false";

            d["Aim"] = FormatLuaFloat((double)numAim.Value);
            d["SniperAim"] = FormatLuaFloat((double)numSniperAim.Value);
            d["FirstShotDelay"] = FormatLuaFloat((double)numFirstShotDelay.Value);
            d["Reaction"] = FormatLuaFloat((double)numReaction.Value);
            d["Recoil"] = FormatLuaFloat((double)numRecoil.Value);
            d["BotGeneralDmg"] = FormatLuaFloat((double)numDamage.Value);

            d["GlobalBullet"] = ((int)numGlobalBullet.Value).ToString(CultureInfo.InvariantCulture);
            d["BoltOneShot"] = chkBoltOneShot.Checked ? "true" : "false";
            d["SV98"] = chkSV98.Checked ? "true" : "false";
            d["M40A5"] = chkM40A5.Checked ? "true" : "false";
            d["M98B"] = chkM98B.Checked ? "true" : "false";
            d["L96"] = chkL96.Checked ? "true" : "false";
            d["JNG90"] = chkJNG90.Checked ? "true" : "false";

            d["PlAssault"] = FormatLuaFloat((double)numPlAssault.Value);
            d["PlCarbine"] = FormatLuaFloat((double)numPlCarbine.Value);
            d["PlLMG"] = FormatLuaFloat((double)numPlLMG.Value);
            d["PlPDW"] = FormatLuaFloat((double)numPlPDW.Value);
            d["PlBoltSniper"] = FormatLuaFloat((double)numPlBoltSniper.Value);
            d["PlSemiSniper"] = FormatLuaFloat((double)numPlSemiSniper.Value);
            d["PlShotgun"] = FormatLuaFloat((double)numPlShotgun.Value);
            d["PlPistol"] = FormatLuaFloat((double)numPlPistol.Value);
            d["PlKnife"] = FormatLuaFloat((double)numPlKnife.Value);
            d["PlVehicles"] = FormatLuaFloat((double)numPlVehicles.Value);

            d["BotAssault"] = FormatLuaFloat((double)numBotAssault.Value);
            d["BotCarabine"] = FormatLuaFloat((double)numBotCarabine.Value);
            d["BotLMG"] = FormatLuaFloat((double)numBotLMG.Value);
            d["BotPDW"] = FormatLuaFloat((double)numBotPDW.Value);
            d["BotSniper"] = FormatLuaFloat((double)numBotSniper.Value);
            d["BotShotgun"] = FormatLuaFloat((double)numBotShotgun.Value);
            d["BotPistol"] = FormatLuaFloat((double)numBotPistol.Value);
            d["BotKnife"] = FormatLuaFloat((double)numBotKnife.Value);
            d["BotVehicles"] = FormatLuaFloat((double)numBotVehicles.Value);
            return d;
        }

        private void ApplyProfileData(Dictionary<string, string> d)
        {
            ApplySizeFilter(0, false);
            isUpdatingControls = true;
            try
            {
                string mapCode = GetDict(d, "Map", "");
                string modeCode = GetDict(d, "Mode", "");
                if (mapCode.Length > 0)
                {
                    SelectMapByCode(mapCode);
                    RefreshModesForSelectedMap(modeCode);
                    if (modeCode.Length > 0) SelectComboKey(cmbMode, modeCode);
                }

                SetNumericClamped(numTickets, ParseInt(GetDict(d, "Tickets", "250"), 250));
                SetNumericClamped(numRoundTime, ParseInt(GetDict(d, "RoundTime", "0"), 0));
                SetNumericClamped(numVehicleRespawn, ParseInt(GetDict(d, "VehicleRespawn", "50"), 50));
                SetNumericClamped(numPlayerRespawn, ParseInt(GetDict(d, "PlayerRespawn", "50"), 50));

                chkRegenHealth.Checked = ParseBool(GetDict(d, "RegenHealth", "true"), true);
                chkKillCam.Checked = ParseBool(GetDict(d, "KillCam", "true"), true);
                chkMiniMap.Checked = ParseBool(GetDict(d, "MiniMap", "true"), true);
                chkFriendlyFire.Checked = ParseBool(GetDict(d, "FriendlyFire", "false"), false);
                chkAllowVehicles.Checked = ParseBool(GetDict(d, "AllowVehicles", "true"), true);
                chkUnlockAll.Checked = ParseBool(GetDict(d, "UnlockAll", "true"), true);
                chkVehicleZoom.Checked = ParseBool(GetDict(d, "VehicleZoom", "true"), true);
                numVehicleZoom.Enabled = chkVehicleZoom.Checked;
                SetNumericClamped(numVehicleZoom, ParseDec(GetDict(d, "VehicleZoomFactor", "2.5"), 2.5m));

                int bots = Math.Max(0, Math.Min(63, ParseInt(GetDict(d, "Bots", "32"), 32)));
                tbBots.Value = bots;
                numBots.Value = bots;

                chkSpawnBothTeams.Checked = ParseBool(GetDict(d, "SpawnBothTeams", "true"), true);
                chkAimForHead.Checked = ParseBool(GetDict(d, "AimForHead", "false"), false);
                chkIgnorePermissions.Checked = ParseBool(GetDict(d, "IgnorePermissions", "true"), true);
                chkUseVehicles.Checked = ParseBool(GetDict(d, "UseVehicles", "true"), true);
                chkUseAirVehicles.Checked = ParseBool(GetDict(d, "UseAirVehicles", "true"), true);
                chkUseJets.Checked = ParseBool(GetDict(d, "UseJets", "true"), true);
                SelectComboKey(cmbBotKit, GetDict(d, "BotKit", "BotKits.RANDOM_KIT"));
                SelectComboKey(cmbBotWeapon, GetDict(d, "BotWeapon", "BotWeapons.Auto"));
                SelectComboKey(cmbBotWeaponSet, GetDict(d, "BotWeaponSet", "WeaponSets.Custom"));
                chkBotsRevive.Checked = ParseBool(GetDict(d, "BotsRevive", "true"), true);
                chkBotsGrenades.Checked = ParseBool(GetDict(d, "BotsGrenades", "true"), true);
                chkBotsDeploy.Checked = ParseBool(GetDict(d, "BotsDeploy", "true"), true);

                SetNumericClamped(numAim, ParseDec(GetDict(d, "Aim", "22.0"), 22.0m));
                SetNumericClamped(numSniperAim, ParseDec(GetDict(d, "SniperAim", "18.0"), 18.0m));
                SetNumericClamped(numFirstShotDelay, ParseDec(GetDict(d, "FirstShotDelay", "0.6"), 0.6m));
                SetNumericClamped(numReaction, ParseDec(GetDict(d, "Reaction", "1.0"), 1.0m));
                SetNumericClamped(numRecoil, ParseDec(GetDict(d, "Recoil", "0.3"), 0.3m));
                SetNumericClamped(numDamage, ParseDec(GetDict(d, "BotGeneralDmg", "0.45"), 0.45m));

                SetNumericClamped(numGlobalBullet, ParseInt(GetDict(d, "GlobalBullet", "100"), 100));
                chkBoltOneShot.Checked = ParseBool(GetDict(d, "BoltOneShot", "true"), true);
                chkSV98.Checked = ParseBool(GetDict(d, "SV98", "true"), true);
                chkM40A5.Checked = ParseBool(GetDict(d, "M40A5", "true"), true);
                chkM98B.Checked = ParseBool(GetDict(d, "M98B", "true"), true);
                chkL96.Checked = ParseBool(GetDict(d, "L96", "true"), true);
                chkJNG90.Checked = ParseBool(GetDict(d, "JNG90", "true"), true);
                SyncBoltSniperCheckboxes();

                SetNumericClamped(numPlAssault, ParseDec(GetDict(d, "PlAssault", "1.0"), 1.0m));
                SetNumericClamped(numPlCarbine, ParseDec(GetDict(d, "PlCarbine", "1.0"), 1.0m));
                SetNumericClamped(numPlLMG, ParseDec(GetDict(d, "PlLMG", "1.0"), 1.0m));
                SetNumericClamped(numPlPDW, ParseDec(GetDict(d, "PlPDW", "1.0"), 1.0m));
                SetNumericClamped(numPlBoltSniper, ParseDec(GetDict(d, "PlBoltSniper", "1.0"), 1.0m));
                SetNumericClamped(numPlSemiSniper, ParseDec(GetDict(d, "PlSemiSniper", "1.0"), 1.0m));
                SetNumericClamped(numPlShotgun, ParseDec(GetDict(d, "PlShotgun", "1.0"), 1.0m));
                SetNumericClamped(numPlPistol, ParseDec(GetDict(d, "PlPistol", "1.0"), 1.0m));
                SetNumericClamped(numPlKnife, ParseDec(GetDict(d, "PlKnife", "1.0"), 1.0m));
                SetNumericClamped(numPlVehicles, ParseDec(GetDict(d, "PlVehicles", "1.0"), 1.0m));

                SetNumericClamped(numBotAssault, ParseDec(GetDict(d, "BotAssault", "0.45"), 0.45m));
                SetNumericClamped(numBotCarabine, ParseDec(GetDict(d, "BotCarabine", "0.45"), 0.45m));
                SetNumericClamped(numBotLMG, ParseDec(GetDict(d, "BotLMG", "0.45"), 0.45m));
                SetNumericClamped(numBotPDW, ParseDec(GetDict(d, "BotPDW", "0.45"), 0.45m));
                SetNumericClamped(numBotSniper, ParseDec(GetDict(d, "BotSniper", "0.45"), 0.45m));
                SetNumericClamped(numBotShotgun, ParseDec(GetDict(d, "BotShotgun", "0.45"), 0.45m));
                SetNumericClamped(numBotPistol, ParseDec(GetDict(d, "BotPistol", "0.45"), 0.45m));
                SetNumericClamped(numBotKnife, ParseDec(GetDict(d, "BotKnife", "0.45"), 0.45m));
                SetNumericClamped(numBotVehicles, ParseDec(GetDict(d, "BotVehicles", "0.45"), 0.45m));
                SyncPresetHighlightFromValues();
            }
            finally
            {
                isUpdatingControls = false;
            }
            UpdateHintsAndSummary();
        }

        private void ApplyBuiltInTemplate(int templateId)
        {
            ApplySizeFilter(0, false);
            if (templateId == 0)
            {
                SelectMapByCode("XP3_Shield");
                RefreshModesForSelectedMap("ConquestLarge0");
                SelectComboKey(cmbMode, "ConquestLarge0");
                SetNumericClamped(numTickets, 400);
                SetNumericClamped(numRoundTime, 0);
                SetNumericClamped(numVehicleRespawn, 35);
                SetNumericClamped(numPlayerRespawn, 40);
                ApplyMatchRulePreset(0);
                chkVehicleZoom.Checked = true;
                SetNumericClamped(numVehicleZoom, 3.0m);
                int bots = PortableStorage.GetHardwareRecommendedBots(64);
                tbBots.Value = bots; numBots.Value = bots;
                chkUseVehicles.Checked = true; chkUseAirVehicles.Checked = true; chkUseJets.Checked = true;
                SelectComboKey(cmbBotKit, "BotKits.RANDOM_KIT");
                SelectComboKey(cmbBotWeapon, "BotWeapons.Auto");
                SelectComboKey(cmbBotWeaponSet, "WeaponSets.Custom");
                ApplyDifficultyPreset(1);
                chkBoltOneShot.Checked = true;
                SetStatus("Plantilla aplicada: Blindados 64 Jugadores.", AccentOrange);
            }
            else if (templateId == 1)
            {
                SelectMapByCode("MP_Subway");
                RefreshModesForSelectedMap("ConquestLarge0");
                SelectComboKey(cmbMode, "ConquestLarge0");
                SetNumericClamped(numTickets, 350);
                SetNumericClamped(numRoundTime, 0);
                SetNumericClamped(numPlayerRespawn, 25);
                ApplyMatchRulePreset(2);
                tbBots.Value = 31; numBots.Value = 31;
                SelectComboKey(cmbBotKit, "BotKits.RANDOM_KIT");
                SelectComboKey(cmbBotWeapon, "BotWeapons.Auto");
                SelectComboKey(cmbBotWeaponSet, "WeaponSets.Class_PDW");
                ApplyDifficultyPreset(1);
                SetStatus("Plantilla aplicada: Infierno en Metro (Solo Infanter\u00eda).", AccentBlue);
            }
            else
            {
                SelectMapByCode("MP_007");
                RefreshModesForSelectedMap("ConquestLarge0");
                SelectComboKey(cmbMode, "ConquestLarge0");
                SetNumericClamped(numTickets, 300);
                SetNumericClamped(numRoundTime, 0);
                SetNumericClamped(numVehicleRespawn, 60);
                SetNumericClamped(numPlayerRespawn, 60);
                ApplyMatchRulePreset(1);
                chkVehicleZoom.Checked = true;
                SetNumericClamped(numVehicleZoom, 3.5m);
                int bots = PortableStorage.GetHardwareRecommendedBots(64);
                tbBots.Value = bots; numBots.Value = bots;
                chkUseVehicles.Checked = true; chkUseAirVehicles.Checked = true; chkUseJets.Checked = true;
                SelectComboKey(cmbBotKit, "BotKits.RANDOM_KIT");
                SelectComboKey(cmbBotWeapon, "BotWeapons.Auto");
                SelectComboKey(cmbBotWeaponSet, "WeaponSets.Class");
                ApplyDifficultyPreset(2);
                chkBoltOneShot.Checked = true;
                SetStatus("Plantilla aplicada: T\u00e1ctico Hardcore + Franco 1-Tiro.", ColorHard);
            }
            UpdateHintsAndSummary();
        }

        // ===== CONTROL EN VIVO (RCON) Y MONITOR =====

        private void LiveMonitorTimer_Tick(object sender, EventArgs e)
        {
            if (activePageIndex == 3 && !chkRconAutoRefresh.Checked && !vuClientWatcherArmed)
            {
                return;
            }
            TriggerLiveStatusPoll(false);
        }

        private void TriggerLiveStatusPoll(bool updateConsoleIfOffline)
        {
            if (Interlocked.CompareExchange(ref isPollingMonitor, 1, 0) != 0) return;
            int rconPort = (int)numRconPort.Value;
            bool checkWatcher = vuClientWatcherArmed && chkAutoCloseServer.Checked;

            ThreadPool.QueueUserWorkItem(delegate
            {
                VuServerStatus st = VuRconClient.QueryServerInfo(rconPort);
                bool clientRunning = false;
                bool serverRunning = false;
                if (checkWatcher)
                {
                    InspectRunningVuProcesses(out serverRunning, out clientRunning);
                }

                Interlocked.Exchange(ref isPollingMonitor, 0);

                try
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            ApplyLiveStatusToUi(st, updateConsoleIfOffline);
                            if (checkWatcher)
                            {
                                HandleAutoCloseWatcher(serverRunning, clientRunning);
                            }
                        });
                    }
                }
                catch
                {
                }
            });
        }

        private void ApplyLiveStatusToUi(VuServerStatus st, bool logIfOffline)
        {
            if (st == null) st = new VuServerStatus();
            lastPolledStatus = st;
            if (st.Online)
            {
                lblServerPill.Text = st.ReadyState >= 2 ? Loc.T("pill_on") : Loc.T("pill_zeus");
                lblServerPill.ForeColor = st.ReadyState >= 2 ? ColorEasy : AccentOrange;

                lblRconState.Text = st.StateLabel;
                lblRconState.ForeColor = st.ReadyState >= 2 ? ColorEasy : AccentOrange;
                lblRconMapMode.Text = Loc.TF("rcon_map", ResolveMapDisplayName(st.MapCode), st.ModeCode);
                lblRconTickets.Text = Loc.TF("rcon_tix", st.Team1Tickets, st.Team2Tickets);
                lblRconPlayers.Text = Loc.TF("rcon_pl", st.Players, st.MaxPlayers, st.ServerName);
            }
            else
            {
                lblServerPill.Text = Loc.T("pill_off");
                lblServerPill.ForeColor = TextMuted;

                lblRconState.Text = Loc.T("rcon_off");
                lblRconState.ForeColor = TextMuted;
                lblRconMapMode.Text = Loc.TF("rcon_map", "-", "-");
                lblRconTickets.Text = Loc.TF("rcon_tix", "-", "-");
                lblRconPlayers.Text = Loc.TF("rcon_pl", 0, 0, "-");
                if (logIfOffline)
                {
                    AppendRconLog("[INFO] RCON 127.0.0.1:" + ((int)numRconPort.Value) + " offline.");
                }
            }
        }

        private void HandleAutoCloseWatcher(bool serverRunning, bool clientRunning)
        {
            if (clientRunning)
            {
                vuClientWasSeenRunning = true;
                return;
            }

            if (vuClientWasSeenRunning && !clientRunning)
            {
                vuClientWatcherArmed = false;
                vuClientWasSeenRunning = false;
                if (serverRunning)
                {
                    // Intentar apagado limpio por RCON y reforzar cerrando solo procesos -server
                    int port = (int)numRconPort.Value;
                    string pwd = txtRconPassword.Text.Trim();
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        if (pwd.Length > 0)
                        {
                            VuRconClient.SendSingleCommand(port, pwd, new string[] { "admin.shutDown" });
                            Thread.Sleep(1500);
                        }
                        try
                        {
                            if (!IsDisposed && IsHandleCreated)
                            {
                                BeginInvoke((MethodInvoker)delegate
                                {
                                    StopRunningVuServer();
                                    SetStatus(Loc.T("autoclose_msg"), AccentCyan);
                                    TriggerLiveStatusPoll(false);
                                });
                            }
                        }
                        catch
                        {
                        }
                    });
                }
            }
        }

        private void BtnRconChangeMap_Click(object sender, EventArgs e)
        {
            MapEntry m = cmbMap.SelectedItem as MapEntry;
            KeyLabelItem md = cmbMode.SelectedItem as KeyLabelItem;
            if (m == null || md == null) return;

            List<string[]> cmds = new List<string[]>();
            cmds.Add(new string[] { "mapList.clear" });
            cmds.Add(new string[] { "mapList.add", m.Code, md.Key, "1" });
            cmds.Add(new string[] { "mapList.runNextRound" });
            RunRconBatchAsync(cmds, "Cambiando mapa en vivo a " + m.DisplayName + " (" + md.Key + ")");
        }

        private void BtnRconSay_Click(object sender, EventArgs e)
        {
            string msg = txtRconChat.Text.Trim();
            if (msg.Length == 0) return;
            List<string[]> cmds = new List<string[]>();
            cmds.Add(new string[] { "admin.say", msg, "all" });
            RunRconBatchAsync(cmds, "admin.say \"" + msg + "\" all");
            txtRconChat.Text = "";
        }

        private void SendCustomRconFromBox()
        {
            string raw = txtRconCmd.Text.Trim();
            if (raw.Length == 0) return;
            string[] words = VuRconClient.ParseCommandLineWords(raw);
            if (words.Length == 0) return;
            List<string[]> cmds = new List<string[]>();
            cmds.Add(words);
            RunRconBatchAsync(cmds, raw);
            txtRconCmd.Text = "";
        }

        private void ExecuteRconQuickCommand(string cmd)
        {
            List<string[]> cmds = new List<string[]>();
            cmds.Add(new string[] { cmd });
            RunRconBatchAsync(cmds, cmd);
        }

        private void RunRconBatchAsync(List<string[]> commands, string displayLabel)
        {
            int port = (int)numRconPort.Value;
            string pwd = txtRconPassword.Text.Trim();
            AppendRconLog("> " + displayLabel);

            ThreadPool.QueueUserWorkItem(delegate
            {
                List<string[]> responses = VuRconClient.SendCommandBatch(port, pwd, commands);
                try
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (responses == null)
                            {
                                AppendRconLog("[ERROR] No se pudo conectar a RCON 127.0.0.1:" + port + ". Verific\u00e1 que el servidor est\u00e9 iniciado.");
                                SetStatus("RCON sin conexi\u00f3n (servidor detenido).", ColorHard);
                                return;
                            }

                            for (int i = 0; i < responses.Count; i++)
                            {
                                string line = string.Join(" | ", responses[i]);
                                if (responses[i].Length > 0 && responses[i][0] == "AUTH_ERROR")
                                {
                                    AppendRconLog("[CLAVE] Error de contrase\u00f1a RCON (" + line + "). Guard\u00e1 Config y reinici\u00e1 el servidor para aplicar admin.password.");
                                    SetStatus("Error de clave RCON: guard\u00e1 y reinici\u00e1 el server.", ColorMedium);
                                }
                                else
                                {
                                    AppendRconLog("  <- " + line);
                                    SetStatus("Comando RCON ejecutado: " + displayLabel, ColorEasy);
                                }
                            }
                            TriggerLiveStatusPoll(false);
                        });
                    }
                }
                catch
                {
                }
            });
        }

        private void AppendRconLog(string text)
        {
            if (txtRconLog == null) return;
            txtRconLog.AppendText(string.Format("[{0:HH:mm:ss}] {1}{2}", DateTime.Now, text, Environment.NewLine));
        }

        private void CopyLocalConnectCommand()
        {
            string cmd = string.Format(CultureInfo.InvariantCulture, "connect 127.0.0.1:{0}", (int)numGamePort.Value);
            try
            {
                Clipboard.SetText(cmd);
                SetStatus(Loc.TF("copied_cmd", cmd), AccentCyan);
            }
            catch
            {
                SetStatus(cmd, AccentCyan);
            }
        }

        // ===== INICIO, ESPERA ZEUS Y CIERRE SEGURO =====

        private void BtnSave_Click(object sender, EventArgs e)
        {
            SaveConfiguration(true);
        }

        private void BtnStopServer_Click(object sender, EventArgs e)
        {
            if (vuLaunchTimer != null && vuLaunchTimer.Enabled)
            {
                vuLaunchTimer.Stop();
                pendingVuPath = null;
                btnLaunch.Enabled = true;
                UpdateLaunchButtonText();
            }

            vuClientWatcherArmed = false;
            vuClientWasSeenRunning = false;

            int stopped = StopRunningVuServer();
            TriggerLiveStatusPoll(false);
            if (stopped > 0) SetStatus(string.Format("Servidor VU detenido ({0} proceso/s).", stopped), ColorMedium);
            else SetStatus("No se detect\u00f3 ning\u00fan Servidor VU activo.", TextMuted);
        }

        private void BtnLaunch_Click(object sender, EventArgs e)
        {
            if (vuLaunchTimer.Enabled) return;

            StopRunningVuServer();
            if (!SaveConfiguration(false)) return;

            string serverExe = txtServerPath.Text.Trim();
            if (!File.Exists(serverExe))
            {
                if (MessageBox.Show(this, "No se encontr\u00f3 el ejecutable del Servidor VU (vu.exe).\n\n\u00bfQuer\u00e9s buscarlo ahora?", "Servidor VU", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes ||
                    !BrowseExecutable("Seleccionar Servidor VU (vu.exe o .lnk)", txtServerPath))
                {
                    return;
                }
                serverExe = txtServerPath.Text.Trim();
            }

            string vuExe = txtVuPath.Text.Trim();
            if (chkLaunchVu.Checked && !File.Exists(vuExe))
            {
                if (MessageBox.Show(this, "No se encontr\u00f3 el ejecutable del Cliente VU (vu.exe).\n\n\u00bfQuer\u00e9s buscarlo ahora?", "Cliente VU", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes &&
                    BrowseExecutable("Seleccionar Cliente VU (vu.exe o .lnk)", txtVuPath))
                {
                    vuExe = txtVuPath.Text.Trim();
                }
                else
                {
                    vuExe = null;
                }
            }

            try
            {
                LaunchServerProcess(serverExe);
            }
            catch (Exception ex)
            {
                SetStatus("Error al iniciar el Servidor VU.", ColorHard);
                MessageBox.Show(this, "La configuraci\u00f3n se guard\u00f3, pero fall\u00f3 el inicio del Servidor VU:\n\n" + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (!chkLaunchVu.Checked || string.IsNullOrEmpty(vuExe) || !File.Exists(vuExe))
            {
                SetStatus(string.Format("Servidor VU iniciado ({0:HH:mm:ss}). Anti-Ping: {1}", DateTime.Now, chkAntiLag.Checked ? "ON" : "OFF"), ColorEasy);
                TriggerLiveStatusPoll(false);
                return;
            }

            int maxWaitSec = (int)numVuDelay.Value;
            if (maxWaitSec <= 0)
            {
                LaunchVuClient(vuExe);
            }
            else
            {
                pendingVuPath = vuExe;
                waitElapsedSeconds = 0;
                waitMaxSeconds = maxWaitSec;
                readySettleSeconds = 0;
                lastServerReadyState = 0;
                Interlocked.Exchange(ref isProbingServer, 0);
                btnLaunch.Enabled = false;
                UpdateLaunchButtonText();
                SetStatus("Servidor VU iniciado. Esperando conexi\u00f3n con Zeus y carga del mapa...", AccentOrange);
                vuLaunchTimer.Start();
            }
        }

        private void LaunchServerProcess(string serverExe)
        {
            string fileNameOnly = Path.GetFileName(serverExe);
            bool isDirectVuExe = string.Equals(fileNameOnly, "vu.exe", StringComparison.OrdinalIgnoreCase);

            string targetExe = serverExe;
            if (chkAntiLag.Checked && !isDirectVuExe && serverExe.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                string detected = PortableStorage.AutoDetectVuExecutable(false);
                if (!string.IsNullOrEmpty(detected) && File.Exists(detected))
                {
                    targetExe = detected;
                    isDirectVuExe = true;
                }
            }

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = targetExe;

            if (isDirectVuExe)
            {
                StringBuilder args = new StringBuilder("-server -dedicated");
                if (chkAntiLag.Checked) args.Append(" -headless");

                string defaultDocsServer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"Battlefield 3\Server");
                if (!string.Equals(ServerFolderPath.TrimEnd('\\'), defaultDocsServer.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    args.Append(" -serverInstancePath \"").Append(ServerFolderPath).Append("\"");
                }

                int gamePort = (int)numGamePort.Value;
                if (gamePort != 25200)
                {
                    args.Append(" -listen 0.0.0.0:").Append(gamePort.ToString(CultureInfo.InvariantCulture));
                }

                int rconPort = (int)numRconPort.Value;
                if (rconPort != 47200)
                {
                    args.Append(" -remoteAdminPort 0.0.0.0:").Append(rconPort.ToString(CultureInfo.InvariantCulture));
                }

                psi.Arguments = args.ToString();
                psi.UseShellExecute = false;
                psi.CreateNoWindow = chkAntiLag.Checked;
            }
            else
            {
                psi.UseShellExecute = true;
            }

            string workDir = Path.GetDirectoryName(targetExe);
            if (!string.IsNullOrEmpty(workDir) && Directory.Exists(workDir))
            {
                psi.WorkingDirectory = workDir;
            }

            launchedServerProcess = Process.Start(psi);
        }

        private void VuLaunchTimer_Tick(object sender, EventArgs e)
        {
            waitElapsedSeconds++;

            if (launchedServerProcess != null)
            {
                try
                {
                    if (launchedServerProcess.HasExited)
                    {
                        vuLaunchTimer.Stop();
                        pendingVuPath = null;
                        btnLaunch.Enabled = true;
                        UpdateLaunchButtonText();
                        SetStatus("El Servidor VU se cerr\u00f3 antes de estar listo.", ColorHard);
                        MessageBox.Show(this, "El Servidor VU se cerr\u00f3 inesperadamente.\n\nDesmarc\u00e1 'Anti-Lag' en 'Rutas y Sistema' y prob\u00e1 iniciar para ver la consola del servidor.", "Servidor VU cerrado", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                }
                catch
                {
                }
            }

            int rconPort = (int)numRconPort.Value;
            if (waitElapsedSeconds >= 4 && lastServerReadyState < 2 && Interlocked.CompareExchange(ref isProbingServer, 1, 0) == 0)
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    int st = VuRconClient.QueryServerState(rconPort);
                    Interlocked.Exchange(ref isProbingServer, 0);
                    try
                    {
                        if (!IsDisposed && IsHandleCreated)
                        {
                            BeginInvoke((MethodInvoker)delegate
                            {
                                if (st > lastServerReadyState) lastServerReadyState = st;
                            });
                        }
                    }
                    catch
                    {
                    }
                });
            }

            if (lastServerReadyState >= 2) readySettleSeconds++;

            if (readySettleSeconds >= 4 || waitElapsedSeconds >= waitMaxSeconds)
            {
                vuLaunchTimer.Stop();
                btnLaunch.Enabled = true;
                string toLaunch = pendingVuPath;
                pendingVuPath = null;
                UpdateLaunchButtonText();
                if (!string.IsNullOrEmpty(toLaunch)) LaunchVuClient(toLaunch);
                return;
            }

            UpdateLaunchButtonText();
            if (lastServerReadyState >= 2)
            {
                SetStatus(string.Format("Servidor listo en Zeus! Abriendo Cliente VU en {0}s...", Math.Max(1, 4 - readySettleSeconds)), ColorEasy);
            }
            else if (lastServerReadyState == 1)
            {
                SetStatus(string.Format("Servidor conectado a Zeus - cargando mapa y mods ({0}s / m\u00e1x {1}s)...", waitElapsedSeconds, waitMaxSeconds), AccentBlue);
            }
            else
            {
                SetStatus(string.Format("Iniciando servidor y conectando a Zeus ({0}s / m\u00e1x {1}s)...", waitElapsedSeconds, waitMaxSeconds), AccentOrange);
            }
        }

        private void LaunchVuClient(string vuExe)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = vuExe;
                psi.UseShellExecute = true;
                string workDir = Path.GetDirectoryName(vuExe);
                if (!string.IsNullOrEmpty(workDir) && Directory.Exists(workDir)) psi.WorkingDirectory = workDir;

                Process.Start(psi);
                if (chkAutoCloseServer.Checked)
                {
                    vuClientWatcherArmed = true;
                    vuClientWasSeenRunning = false;
                }
                SetStatus(string.Format("Servidor y Cliente VU iniciados ({0:HH:mm:ss}). {1}", DateTime.Now, chkAutoCloseServer.Checked ? "Auto-cierre activo." : "F12: bots | Z/Click Der.: zoom."), ColorEasy);
                TriggerLiveStatusPoll(false);
            }
            catch (Exception ex)
            {
                SetStatus("Servidor activo, pero fall\u00f3 al abrir Cliente VU.", ColorHard);
                MessageBox.Show(this, "El servidor inici\u00f3, pero no se pudo abrir VU:\n\n" + ex.Message, "Error Cliente VU", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void UpdateLaunchButtonText()
        {
            if (vuLaunchTimer != null && vuLaunchTimer.Enabled)
            {
                if (lastServerReadyState >= 2) btnLaunch.Text = Loc.TF("btn_wait_ready", Math.Max(1, 4 - readySettleSeconds));
                else if (lastServerReadyState == 1) btnLaunch.Text = Loc.TF("btn_wait_map", waitElapsedSeconds);
                else btnLaunch.Text = Loc.TF("btn_wait_zeus", waitElapsedSeconds);
                return;
            }
            btnLaunch.Text = chkLaunchVu.Checked ? Loc.T("btn_launch_both") : Loc.T("btn_launch_srv");
        }

        private int StopRunningVuServer()
        {
            int stopped = 0;
            HashSet<int> killedIds = new HashSet<int>();

            try
            {
                if (launchedServerProcess != null && !launchedServerProcess.HasExited)
                {
                    int pid = launchedServerProcess.Id;
                    launchedServerProcess.Kill();
                    launchedServerProcess.WaitForExit(2000);
                    killedIds.Add(pid);
                    stopped++;
                }
            }
            catch
            {
            }
            finally
            {
                launchedServerProcess = null;
            }

            bool wmiOk = false;
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'vu.exe'"))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    wmiOk = true;
                    foreach (ManagementObject obj in results)
                    {
                        try
                        {
                            object pidObj = obj["ProcessId"];
                            object cmdObj = obj["CommandLine"];
                            if (pidObj == null || cmdObj == null) continue;
                            int pid = Convert.ToInt32(pidObj, CultureInfo.InvariantCulture);
                            if (killedIds.Contains(pid)) continue;
                            string cmd = cmdObj.ToString();
                            if (cmd.IndexOf("-server", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                cmd.IndexOf("-dedicated", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                Process.GetProcessById(pid).Kill();
                                killedIds.Add(pid);
                                stopped++;
                            }
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
                wmiOk = false;
            }

            if (!wmiOk)
            {
                try
                {
                    Process[] procs = Process.GetProcessesByName("vu");
                    for (int i = 0; i < procs.Length; i++)
                    {
                        if (!killedIds.Contains(procs[i].Id) &&
                            procs[i].MainWindowTitle != null &&
                            procs[i].MainWindowTitle.IndexOf("Server", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            procs[i].Kill();
                            stopped++;
                        }
                    }
                }
                catch
                {
                }
            }

            return stopped;
        }

        private static void InspectRunningVuProcesses(out bool serverRunning, out bool clientRunning)
        {
            serverRunning = false;
            clientRunning = false;
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE Name = 'vu.exe'"))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        string cmd = obj["CommandLine"] != null ? obj["CommandLine"].ToString() : "";
                        bool isServer = cmd.IndexOf("-server", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                        cmd.IndexOf("-dedicated", StringComparison.OrdinalIgnoreCase) >= 0;
                        bool isCrash = cmd.IndexOf("-crashserver", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (isServer) serverRunning = true;
                        else if (!isCrash) clientRunning = true;
                    }
                }
            }
            catch
            {
            }
        }

        // ===== UTILIDADES DE PARSEO Y LUA =====

        private void SelectMapByCode(string code)
        {
            for (int i = 0; i < cmbMap.Items.Count; i++)
            {
                MapEntry e = cmbMap.Items[i] as MapEntry;
                if (e != null && string.Equals(e.Code, code, StringComparison.OrdinalIgnoreCase))
                {
                    cmbMap.SelectedIndex = i;
                    return;
                }
            }
        }

        private static void SelectComboKey(ComboBox cb, string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            for (int i = 0; i < cb.Items.Count; i++)
            {
                KeyLabelItem item = cb.Items[i] as KeyLabelItem;
                if (item != null && string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    cb.SelectedIndex = i;
                    return;
                }
            }
        }

        private string ResolveMapDisplayName(string code)
        {
            for (int i = 0; i < allMaps.Count; i++)
            {
                if (string.Equals(allMaps[i].Code, code, StringComparison.OrdinalIgnoreCase))
                {
                    return allMaps[i].DisplayName;
                }
            }
            return code;
        }

        private static string SanitizeProfileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (Array.IndexOf(invalid, c) < 0) sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        private static string GetDict(Dictionary<string, string> d, string key, string fallback)
        {
            string val;
            if (d != null && d.TryGetValue(key, out val) && val != null) return val;
            return fallback;
        }

        private static int ParseInt(string s, int fallback)
        {
            int v;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        private static decimal ParseDec(string s, decimal fallback)
        {
            decimal v;
            return decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        private static bool ParseBool(string s, bool fallback)
        {
            if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;
            return fallback;
        }

        private static bool IsClose(decimal a, decimal b) { return Math.Abs(a - b) < 0.02m; }

        private static void SetNumericClamped(NumericUpDown control, decimal value)
        {
            if (value < control.Minimum) value = control.Minimum;
            if (value > control.Maximum) value = control.Maximum;
            control.Value = value;
        }

        private static decimal ReadClampedDecimal(string content, string key, decimal fallback, decimal min, decimal max)
        {
            double val;
            if (TryReadLuaNumber(content, key, out val))
            {
                decimal d = (decimal)val;
                if (d < min) d = min;
                if (d > max) d = max;
                return d;
            }
            return fallback;
        }

        private static bool TryReadStartupInt(string content, string varName, out int value)
        {
            value = 0;
            Match m = Regex.Match(content, @"^[ \t]*" + Regex.Escape(varName) + @"[ \t]+([0-9]+)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryReadStartupBool(string content, string varName, out bool value)
        {
            value = false;
            Match m = Regex.Match(content, @"^[ \t]*" + Regex.Escape(varName) + @"[ \t]+(true|false)\b", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            if (!m.Success) return false;
            value = string.Equals(m.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
            return true;
        }

        private static string UpsertStartupVar(string content, string varName, string formattedValue)
        {
            int hits = 0;
            string pattern = @"^([ \t]*" + Regex.Escape(varName) + @"[ \t]+)[^\r\n]*";
            string updated = Regex.Replace(content, pattern, delegate(Match m)
            {
                hits++;
                return m.Groups[1].Value + formattedValue;
            }, RegexOptions.Multiline | RegexOptions.IgnoreCase);

            if (hits == 0)
            {
                string prefix = (updated.Length > 0 && !updated.EndsWith("\n")) ? Environment.NewLine : "";
                updated = updated + prefix + varName + " " + formattedValue;
            }
            return updated;
        }

        private static string FormatLuaFloat(double value)
        {
            return value.ToString("0.0##", CultureInfo.InvariantCulture);
        }

        private static bool TryReadLuaNumber(string content, string exactKey, out double value)
        {
            value = 0.0;
            Match m = Regex.Match(content, @"^[ \t]*" + Regex.Escape(exactKey) + @"[ \t]*=[ \t]*(-?[0-9]+(?:\.[0-9]+)?)", RegexOptions.Multiline);
            return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryReadLuaBool(string content, string exactKey, out bool value)
        {
            value = false;
            Match m = Regex.Match(content, @"^[ \t]*" + Regex.Escape(exactKey) + @"[ \t]*=[ \t]*(true|false)\b", RegexOptions.Multiline);
            if (!m.Success) return false;
            value = string.Equals(m.Groups[1].Value, "true", StringComparison.Ordinal);
            return true;
        }

        private static bool TryReadLuaEnum(string content, string exactKey, out string value)
        {
            value = "";
            Match m = Regex.Match(content, @"^[ \t]*" + Regex.Escape(exactKey) + @"[ \t]*=[ \t]*([A-Za-z0-9_]+\.[A-Za-z0-9_]+)", RegexOptions.Multiline);
            if (!m.Success) return false;
            value = m.Groups[1].Value;
            return true;
        }

        private static string ReplaceLuaNumber(string content, string keyPattern, string formattedNumber, out int replaceCount)
        {
            int hits = 0;
            string result = Regex.Replace(content, @"^([ \t]*" + keyPattern + @"[ \t]*=[ \t]*)(-?[0-9]+(?:\.[0-9]+)?)", delegate(Match m)
            {
                hits++;
                return m.Groups[1].Value + formattedNumber;
            }, RegexOptions.Multiline);
            replaceCount = hits;
            return result;
        }

        private static string ReplaceLuaBool(string content, string exactKey, bool value, out int replaceCount)
        {
            int hits = 0;
            string lit = value ? "true" : "false";
            string result = Regex.Replace(content, @"^([ \t]*" + Regex.Escape(exactKey) + @"[ \t]*=[ \t]*)(true|false)\b", delegate(Match m)
            {
                hits++;
                return m.Groups[1].Value + lit;
            }, RegexOptions.Multiline);
            replaceCount = hits;
            return result;
        }

        private static string ReplaceLuaString(string content, string exactKey, string value, out int replaceCount)
        {
            int hits = 0;
            string result = Regex.Replace(content, @"^([ \t]*" + Regex.Escape(exactKey) + @"[ \t]*=[ \t]*""?)([^"",\r\n]+)(""?)", delegate(Match m)
            {
                hits++;
                return m.Groups[1].Value + value + m.Groups[3].Value;
            }, RegexOptions.Multiline);
            replaceCount = hits;
            return result;
        }

        private static string ReplaceLuaEnum(string content, string exactKey, string enumLiteral)
        {
            return Regex.Replace(content, @"^([ \t]*" + Regex.Escape(exactKey) + @"[ \t]*=[ \t]*)([A-Za-z0-9_]+\.[A-Za-z0-9_]+)", delegate(Match m)
            {
                return m.Groups[1].Value + enumLiteral;
            }, RegexOptions.Multiline);
        }

        private void SetStatus(string message, Color color)
        {
            lblStatus.Text = message;
            lblStatus.ForeColor = color;
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
