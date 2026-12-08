-- DcsFront: reports what happens in the campaign mission to DcsFront.exe via dcs.log (which reads it).
-- Only env.info – no change to MissionScripting.lua needed. Lines: DCSFRONT|token|kind|absTime|...
--   START / T (every minute) / POS group x z altitude / DEAD name x z / KILL shooter target weapon / EJECT, PILOTDEAD, TAKEOFF name
--   LAND name place / IMPACT weapon x z explosive_kg / BRIDGE x z hits types / TRAIN group result / END
--   SPAWN group units / OUT group units x z: schedule group created in the bubble around the players or removed when leaving it
--   BIRTH / LEAVE unit player: human boards or leaves the aircraft
--   SAM key harm|auto: IADS – battery shuts down ahead of a HARM or has lost its early warning (autonomous)
--   AIHOME unit ok|error: multiplayer, human left the aircraft in flight – the AI flies it home
--   MENU unit question [key]: F10 -> Campaign (situation, jtac, tasks, next, pick) – the app answers via the hook (say/mark/smoke/menu)
-- Multiplayer names: "F12-2K" = AI replacement, "F12-2U" = seat to board again; reported is always "F12-2".
do
  local D = DCSFRONT or {}
  local token = D.token or "?"
  local function f0(v) return string.format("%.0f", v) end
  local function log(kind, ...)
    local parts = { "DCSFRONT", token, kind, f0(timer.getAbsTime()) }
    for _, v in ipairs({ ... }) do parts[#parts + 1] = (tostring(v):gsub("|", "/")) end
    env.info(table.concat(parts, "|"))
  end
  local function raw(o)
    if not o then return nil end
    local ok, n = pcall(o.getName, o)
    return ok and n or nil
  end
  local function name(o) local n = raw(o) return n and (n:gsub("^(F%d+%-%d+)[KU]$", "%1")) end
  local function pos(o)
    local ok, p = pcall(o.getPoint, o)
    if ok and p then return f0(p.x), f0(p.z) end
    return "0", "0"
  end
  local function key(n) return n and n:match("^(%a%d+)") end
  local dead, quiet = {}, {}          -- dead units (never respawn them); groups the script just removed itself
  local gone, seated = {}, {}         -- multiplayer: machines the script just replaced (no loss); occupied seats "F12-2U"
  D.blocked = {}                      -- seats that are no longer selectable (landed, lost, AI flying) – read by DcsFrontHook.lua
  local function block(n) D.blocked[n] = true D.blocked[n .. "U"] = true end
  local mp = {}                       -- multiplayer functions (below)
