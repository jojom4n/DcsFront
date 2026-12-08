// Lua suite - mission Lua and the spawn bubble harness - LuaTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Diagnostics;
using System.Text.RegularExpressions;

namespace DcsFront;

static class LuaTest
{
    internal static void Run(Action<bool, string> check)
    {
        var luae = Path.Combine(Theater.FindDcs(), "bin", "luae.exe");
        if (!File.Exists(luae)) { check(true, "Lua syntax: luae.exe of the DCS installation missing - not checked"); return; }
        var chk = Path.Combine(Path.GetTempPath(), "DcsFront-chk.lua");
        File.WriteAllText(chk, "for i = 1, #arg do local f, e = loadfile(arg[i]) print(f and 'OK' or ('ERROR ' .. tostring(e))) end");
        var script = Path.Combine(Path.GetTempPath(), "DcsFront-mission.lua");
        File.WriteAllText(script, Lua.MissionScript());          // mod/lua fragments assembled, exactly as in the .miz
        var files = new[] { script }.Concat(Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "mod"), "*.lua")).ToArray();
        using var p = Process.Start(new ProcessStartInfo(luae, string.Join(" ", files.Prepend(chk).Select(f => $"\"{f}\""))) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(20000);
        check(o.Split('\n').Count(l => l.StartsWith("OK")) == files.Length, $"Lua syntax ({files.Length} files, Lua from DCS): " + o.Replace("\r", "").Replace("\n", " ").Trim());
        var bub = Path.Combine(Path.GetTempPath(), "DcsFront-bubble.lua");
        File.WriteAllText(bub, BubbleLua);
        using var q = Process.Start(new ProcessStartInfo(luae, $"\"{bub}\" \"{script}\"") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var bo = q.StandardOutput.ReadToEnd().Replace("\r", "").Trim(); q.WaitForExit(20000);
        var last = bo.Split('\n')[^1].Split('|');
        check(last[0] == "OK" && !bo.Contains("ERROR schedule"), last.Length > 1 ? last[1] + (bo.Contains("ERROR schedule") ? " · " + bo : "") : "bubble test: " + bo);
        var ct = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tests", "campaigntest.lua"));   // repo: script with DCS stand-ins
        if (!File.Exists(ct)) return;
        using var r = Process.Start(new ProcessStartInfo(luae, $"\"{ct}\" \"{script}\"") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var ro = r.StandardOutput.ReadToEnd().Replace("\r", "").Trim(); r.WaitForExit(20000);
        check(ro.EndsWith("ALL OK"), "mission script with DCS stand-ins (bubble, trains, hook, multiplayer, IADS): " + string.Join(" · ", ro.Split('\n').Where(l => !l.StartsWith("DCSFRONT"))));
        using var h = Process.Start(new ProcessStartInfo(luae, $"\"{Path.Combine(Path.GetDirectoryName(ct)!, "hooktest.lua")}\" \"{Path.Combine(AppContext.BaseDirectory, "mod", "DcsFrontHook.lua")}\"") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var ho = h.StandardOutput.ReadToEnd().Replace("\r", "").Trim(); h.WaitForExit(20000);
        check(ho.EndsWith("ALL OK"), "hook with DCS stand-ins (commands, multiplayer client/server, weapon list): " + ho);
    }

    /// Bubble logic of the mission script with DCS stand-ins (call: luae bubble.lua DcsFront.lua).
    const string BubbleLua = """
-- Bubble logic of mod/DcsFront.lua with DCS stand-ins: player at 0/0, ground groups 5-50 km, air groups 20-180 km.
-- Expected: the next one first, budget ground 300 vehicles / air 40 aircraft. Call: luae bubble.lua ../mod/DcsFront.lua
local T, sched, groups, spawned = 0, {}, {}, {}
local function auto() return setmetatable({}, { __index = function() return auto() end, __call = function() return nil end }) end
setmetatable(_G, { __index = function(_, k) return auto() end })
timer = { getTime = function() return T end, getAbsTime = function() return T end,
  scheduleFunction = function(f, a, t) sched[#sched + 1] = { f = f, a = a, t = t } return #sched end, removeFunction = function() end }
env = { info = function(s) local n = s:match("|SPAWN|%d+|([^|]+)|") if n then spawned[#spawned + 1] = n end end, error = print, warning = print }
local player = { isExist = function() return true end, getPoint = function() return { x = 0, y = 3000, z = 0 } end,
  getGroup = function() return { getID = function() return 1 end } end, getName = function() return "F1-1" end }
coalition = { side = { NEUTRAL = 0, RED = 1, BLUE = 2 }, getGroups = function() return {} end, getPlayers = function() return { player } end,
  addGroup = function(c, cat, g)
    local us = {}
    for _, u in ipairs(g.units) do us[#us + 1] = { isExist = function() return true end, getLife = function() return 1 end,
      getPoint = function() return { x = u.x, y = 0, z = u.y } end, getName = function() return u.name end } end
    groups[g.name] = { isExist = function() return true end, getUnits = function() return us end, getSize = function() return #us end,
      getName = function() return g.name end, destroy = function() groups[g.name] = nil end }
  end }
Group = { getByName = function(n) return groups[n] end, Category = { AIRPLANE = 0, HELICOPTER = 1, GROUND = 2, SHIP = 3, TRAIN = 4 } }
Unit = { getByName = function() return nil end }
land = { getHeight = function() return 0 end }

local S = {}
local function entry(k, cat, d, n, r)
  local units = {}
  for i = 1, n do units[i] = { name = k .. "-" .. i, x = d + i, y = 0 } end
  S[#S + 1] = { n = k .. " Test", k = k, c = 2, cat = cat, r = r,
    g = { name = k .. " Test", route = { points = { { x = d, y = 0, alt = 3000, ETA = 0, task = { params = { tasks = {} } } }, { x = d + 1000, y = 0, alt = 3000, ETA = 7200, task = { params = { tasks = {} } } } } }, units = units } }
end
for i = 10, 1, -1 do entry("U" .. i, 2, i * 5000, 40, 55560) end           -- far ones first in the list: the order must not matter
for i = 12, 1, -1 do entry("F" .. i, 0, i * 15000, 4, 185200) end
DCSFRONT = { token = "t", side = 2, player = "F1-1", max = 300, maxAir = 40, spawn = S }

dofile(arg[1])
T = 5
for _, s in ipairs(sched) do if s.t <= T then local ok, err = pcall(s.f, s.a, T) if not ok then print("ERROR schedule: " .. tostring(err)) end end end
local have = {}
for _, n in ipairs(spawned) do have[n:match("^(%a%d+)")] = true end
local ok = true
for i = 1, 8 do ok = ok and have["U" .. i] == true end                       -- 7x40 = 280 < 300 -> the 8th still comes, then full
for i = 9, 10 do ok = ok and not have["U" .. i] end
for i = 1, 10 do ok = ok and have["F" .. i] == true end                      -- 10x4 = 40
for i = 11, 12 do ok = ok and not have["F" .. i] end
print((ok and "OK" or "ERROR") .. "|bubble in the mission script (DCS stand-ins): " .. #spawned .. " groups created, ground U1-U8, air F1-F10 - the next one first, budget 300 vehicles / 40 aircraft")
""";
}
