-- DcsFront (Hook, optional): feeds the app's live commands into the running campaign mission – new flights, formations, convoys, removals.
-- Location: Saved Games\DCS\Scripts\Hooks (like SRS), no change to DCS files. The app drops Lua commands as
-- %TMP%\DcsFront-Cmd\*.lua; the hook runs them via net.dostring_in('mission', 'a_do_script(...)') inside the mission script and deletes them.
-- Without a campaign mission nothing happens (every command checks the mission's token).
-- Multiplayer: load.miz holds the path of the new campaign mission – the server loads it (net.load_mission).
-- Seat choice: machines that have landed, been lost or are being flown home by the AI (DCSFRONT.blocked) are locked.
-- Only the server (or single player) runs commands; a client that joined on the same PC leaves them lying there.
-- Weapon database: once per DCS start, CLSID -> wsType of the weapon from the DCS database to %TMP%\DcsFront-Weapons.txt (airbase stocks in the mission).
local lfs = require('lfs')
local dir = (os.getenv('TMP') or os.getenv('TEMP') or '') .. '\\DcsFront-Cmd'
local cb, nextPoll, exported = {}, 0, false
local Sim = Sim or DCS

local function exportWeapons()
  exported = true
  local ok, DB = pcall(require, 'me_db_api')
  if not ok or type(DB) ~= 'table' or type(DB.db) ~= 'table' or not DB.db.Weapons then return end
  local out = {}
  for _, cat in pairs(DB.db.Weapons.Categories or {}) do
    for _, l in pairs(cat.Launchers or {}) do
      local w = l.wsTypeOfWeapon or l.attribute
      if type(l.CLSID) == 'string' and type(w) == 'table' and type(w[1]) == 'number' and type(w[2]) == 'number' and type(w[3]) == 'number' and type(w[4]) == 'number' then
        out[#out + 1] = string.format('%s;%d;%d;%d;%d;%d', l.CLSID, w[1], w[2], w[3], w[4], tonumber(l.Count) or 1)
      end
    end
  end
  if #out == 0 then return end
  local h = io.open((os.getenv('TMP') or os.getenv('TEMP') or '') .. '\\DcsFront-Weapons.txt', 'w')
  if h then h:write(table.concat(out, '\n'), '\n') h:close() end
  net.log('DcsFrontHook: ' .. #out .. ' launchers exported')
end

local function client() return DCS.isMultiplayer and DCS.isMultiplayer() and DCS.isServer and not DCS.isServer() end

function cb.onSimulationFrame()
  if not exported then pcall(exportWeapons) end
  local now = os.clock()
  if now < nextPoll then return end
  nextPoll = now + 1
  if client() or not lfs.attributes(dir) then return end
  local files = {}
  for f in lfs.dir(dir) do if f:sub(-4) == '.lua' or f == 'load.miz' then files[#files + 1] = f end end
  table.sort(files)
  for _, f in ipairs(files) do
    local path = dir .. '\\' .. f
    local h = io.open(path, 'r')
    if h then
      local code = h:read('*a')
      h:close()
      os.remove(path)
      local ok, err
      if f == 'load.miz' then ok, err = pcall(net.load_mission, code)
      else ok, err = pcall(net.dostring_in, 'mission', 'a_do_script(' .. string.format('%q', code) .. ')') end
      if not ok then net.log('DcsFrontHook: ' .. tostring(err)) end
    end
  end
end

function cb.onPlayerTryChangeSlot(playerID, side, slotID)
  local ok, name = pcall(DCS.getUnitProperty, slotID, DCS.UNIT_NAME)
  if not ok or type(name) ~= 'string' then return end
  local ok2, r = pcall(net.dostring_in, 'server', 'return DCSFRONT and DCSFRONT.blocked and DCSFRONT.blocked[' .. string.format('%q', name) .. '] and "1" or ""')
  if ok2 and r == '1' then
    net.send_chat_to('Campaign: this aircraft has landed, is lost or is flying home under AI control - please choose another slot.', playerID)
    return false
  end
end

Sim.setUserCallbacks(cb)
net.log('DcsFrontHook loaded')
