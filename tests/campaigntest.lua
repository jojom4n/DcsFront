-- Offline test of mod\DcsFront.lua with a hand-built DCS API:
-- "C:\Program Files\Eagle Dynamics\DCS World\bin\luae.exe" tests\campaigntest.lua mod\DcsFront.lua
local T, queue, out, handlers = 0, {}, {}, {}
env = { info = function(s) out[#out + 1] = s end, error = function(s) print("ENV ERROR " .. s) end }
timer = { getTime = function() return T end, getAbsTime = function() return 25200 + T end,
          scheduleFunction = function(f, a, t) queue[#queue + 1] = { f = f, a = a, t = t } end }
world = { event = { S_EVENT_SHOT = 1, S_EVENT_TAKEOFF = 3, S_EVENT_LAND = 4, S_EVENT_CRASH = 5, S_EVENT_EJECTION = 6, S_EVENT_DEAD = 8,
                    S_EVENT_PILOT_DEAD = 9, S_EVENT_MISSION_END = 12, S_EVENT_KILL = 28, S_EVENT_UNIT_LOST = 30, S_EVENT_BIRTH = 15, S_EVENT_PLAYER_LEAVE_UNIT = 21 },
          addEventHandler = function(h) handlers[#handlers + 1] = h end }
coalition = { side = { RED = 1, BLUE = 2 }, getCountryCoalition = function(c) return c == 0 and 1 or 2 end }
AI = { Option = { Ground = { id = { ALARM_STATE = 9 }, val = { ALARM_STATE = { AUTO = 0, GREEN = 1, RED = 2 } } } } }
local alarms = {}
coalition.getPlayers = function() return {} end           -- single-player path: the player via DCSFRONT.player
Group = { Category = { AIRPLANE = 0 } }
local function obj(n, x, z)
  return { getName = function() return n end, getPoint = function() return { x = x, y = 5000, z = z } end,
           isExist = function() return true end, getLife = function() return 1 end }
end
local me = { x = 100, z = 200 }                                       -- player: position movable during the test
local lead = { getName = function() return "F12-1" end, getPoint = function() return { x = me.x, y = 5000, z = me.z } end,
               isExist = function() return true end, getLife = function() return 1 end, inAir = function() return true end }
Unit = { getByName = function(n) return n == "F12-1" and lead or nil end }
local bandit = { isExist = function() return true end, getLife = function() return 1 end, getPoint = function() return { x = me.x + 92600, y = 6096, z = me.z } end }
coalition.getGroups = function(side)
  if side == 2 then return { { getName = function() return "F12 Enfield 1" end, getUnits = function() return { lead } end } } end
  return { { getName = function() return "Foreign" end, getUnits = function() return {} end }, { getName = function() return "Bandit" end, getUnits = function() return { bandit } end } }
end
local function pt(x, z, eta, alt, tasks) return { x = x, y = z, alt = alt or 0, ETA = eta, type = "Turning Point", action = "Turning Point", task = { id = "ComboTask", params = { tasks = tasks or {} } } } end
local function units(pre, n, x, z) local u = {} for i = 1, n do u[i] = { name = pre .. "-" .. i, type = "T", x = x + i * 10, y = z } end return u end
DCSFRONT = { token = "tok", bridges = { { x = 500, z = 600 } }, player = "F12-1", max = 400,
            trains = { { g = "C7 Train", id = 7, n = 4, c = 2, tx = 9000, tz = 9000 }, { g = "C8 Train", id = 8, n = 2, c = 0, tx = 60000, tz = 60000 } },
            spawn = {
              -- flight: starts at t=100 at (0,0), flies to (100 km, 0) by t=1100, then lands; standing CAP task on the first point
              { n = "F20 Colt 1", k = "F20", c = 2, cat = 0, r = 185200, dep = "U6",
                g = { name = "F20 Colt 1", route = { points = { pt(0, 0, 100, 6000, { { id = "EngageTargets" } }), pt(100000, 0, 1100, 6000), pt(150000, 0, 2100, 0) } }, units = units("F20", 2, 0, 0) } },
              -- battalion stands 300 km away: only in the bubble once the player flies there
              { n = "U5 Bn", k = "U5", c = 0, cat = 2, r = 74080, g = { name = "U5 Bn", route = { points = { pt(300000, 0, 0) } }, units = units("U5", 3, 300000, 0) } },
              -- strike target of F20 (far away): comes along with the attacker, even outside the bubble
              { n = "U6 Target", k = "U6", c = 0, cat = 2, r = 74080, g = { name = "U6 Target", route = { points = { pt(0, 500000, 0) } }, units = units("U6", 2, 0, 500000) } },
              -- convoy drives t=0..1000 from (400 km, 0) to (400 km, 100 km): appears later at its planned position
              { n = "C9 Convoy", k = "C9", c = 2, cat = 2, r = 74080, g = { name = "C9 Convoy", route = { points = { pt(400000, 0, 0), pt(400000, 100000, 1000) } }, units = units("C9", 2, 400000, 0) } },
              -- freight trains at the start: 7 finds a track, 8 does not
              { n = "C7 Train", k = "C7", c = 2, cat = 2, r = 74080, g = { name = "C7 Train", route = { points = { pt(1000, 1000, 0) } }, units = units("C7", 4, 1000, 1000) } },
              { n = "C8 Train", k = "C8", c = 0, cat = 2, r = 74080, g = { name = "C8 Train", route = { points = { pt(50000, 50000, 0) } }, units = units("C8", 2, 50000, 50000) } },
              -- SAM battery 30 km in front of the player, net = early-warning radar O41 (not in the mission)
              { n = "O40 SAM", k = "O40", c = 0, cat = 2, r = 74080, iads = 40000, net = { "O41" }, g = { name = "O40 SAM", route = { points = { pt(30000, 0, 0) } }, units = units("O40", 2, 30000, 0) } },
              -- artillery near the start: fires at the enemy front
              { n = "U11 Art", k = "U11", c = 2, cat = 2, r = 74080, fire = { x = 15000, z = 0 }, g = { name = "U11 Art", route = { points = { pt(1000, 0, 0) } }, units = units("U11", 3, 1000, 0) } },
            },
            side = 2, awacs = "Overlord", smoke = { { x = 1, z = 2, p = 1 } }, craters = { { x = 3, z = 4 } }, wh = { [22] = { { 4, 4, 7, 24 } } } }
world.getAirbases = function()
  local wh = { getLiquidAmount = function() return 41500 end, getItemCount = function(_, t) return t[4] == 24 and 7 or 0 end }
  return { { getID = function() return 22 end, getWarehouse = function() return wh end }, { getID = function() return 5 end } }
end
local texts, smokes, pushed = {}, 0, {}
Object = { Category = { SCENERY = 5 } }
world.VolumeType = { SPHERE = 2 }
-- Track only near (0..20000): train 7 finds one, train 8 does not. addGroup only knows format B (loco + wagons) for trains.
land = { getHeight = function() return 10 end, isVisible = function() return true end, getClosestPointOnRoads = function(kind, x, z) if kind == "railroads" and x < 20000 then return x + 200, z end return 0, 0 end }
local groups, destroyed, added = {}, {}, {}
coalition.addGroup = function(c, cat, g)
  if cat == 4 and g.units[1].type ~= "Locomotive" then return end
  groups[g.name] = g added[#added + 1] = g.name
end
Group.getByName = function(n)
  local g = groups[n]
  if not g then return nil end
  local us = {}
  for _, u in ipairs(g.units) do us[#us + 1] = { isExist = function() return true end, getLife = function() return 1 end, getPoint = function() return { x = u.x, y = 0, z = u.y } end } end
  return { isExist = function() return true end, getSize = function() return #g.units end, getUnits = function() return us end,
           destroy = function() destroyed[n] = (destroyed[n] or 0) + 1 groups[n] = nil end,
           getController = function() return { pushTask = function(_, task) pushed[#pushed + 1] = { n = n, task = task } end, setOption = function(_, id, v) if id == 9 then alarms[n] = v end end } end }
end
local booms = 0
trigger = { action = { explosion = function() booms = booms + 1 end, effectSmokeBig = function() smokes = smokes + 1 end,
                       outTextForCoalition = function(side, s) texts[#texts + 1] = side .. ":" .. s end } }
world.searchObjects = function(cat, vol, f)
  for _, t in ipairs({ "house_1", "Bridge_Rail_1" }) do f({ getTypeName = function() return t end, getPoint = function() return vol.params.point end }) end
end
dofile(arg[1])

local function run(to)
  while true do
    table.sort(queue, function(a, b) return a.t < b.t end)
    local q = queue[1]
    if not q or q.t > to then break end
    table.remove(queue, 1)
    T = q.t
    local r = q.f(q.a, T)
    if r then queue[#queue + 1] = { f = q.f, a = q.a, t = r } end
  end
  T = to
end
local function fire(e) for _, h in ipairs(handlers) do h:onEvent(e) end end

local alive = true
local bomb = { isExist = function() return alive end, getPoint = function() return { x = 1000, y = 0, z = 2000 } end,
               getDesc = function() return { category = 3, typeName = "Mk_84", warhead = { explosiveMass = 429 } } end }
local aam = { isExist = function() return true end, getPoint = function() return { x = 0, y = 0, z = 0 } end,
              getDesc = function() return { category = 1, missileCategory = 1, typeName = "AIM_120" } end }
local fail = 0
local function ok(c, m) if not c then print("ERROR: " .. m) fail = fail + 1 end end
math.random = function(a) return a or 0.1 end                          -- IADS rolls the dice: always shut down
run(10)
ok(groups["C7 Rail"] and #groups["C7 Rail"].units == 5 and destroyed["C7 Train"], "train 7: loco + 4 wagons instead of trucks")
ok(groups["C8 Train"] and not groups["C8 Rail"], "train 8 without a track stays a truck column")
ok(not groups["F20 Colt 1"] and not groups["U5 Bn"] and not groups["C9 Convoy"], "nothing before the schedule time / outside the bubble")
fire({ id = 1, initiator = lead, weapon = bomb })
fire({ id = 1, initiator = lead, weapon = aam })
run(11) alive = false run(12)
fire({ id = 28, initiator = lead, target = obj("O5-1-r", 0, 0), weapon_name = "AGM_88" })
fire({ id = 8, initiator = obj("O5-1-r", 300, 400) })
fire({ id = 8, initiator = { getName = function() error("gone") end } })     -- an error in the object must not break anything
fire({ id = 6, initiator = lead })
fire({ id = 4, initiator = lead, place = obj("Kutaisi", 0, 0) })
run(70)
run(120)
ok(groups["F20 Colt 1"] and groups["F20 Colt 1"].route.points[1].x == 0, "flight appears at the first waypoint at its start time")
ok(groups["U6 Target"], "strike target appears with the attacker, even outside the bubble")
-- player flies to the battalion and to the convoy
me.x, me.z = 260000, 0 run(130)
ok(groups["U5 Bn"] and #groups["U5 Bn"].units == 3, "battalion appears when the player is near")
fire({ id = 8, initiator = obj("U5-2", 300000, 0) })
me.x, me.z = 400000, 60000 run(500)
local c9 = groups["C9 Convoy"]
ok(c9 and #c9.route.points == 2 and math.abs(c9.units[1].y - 13400) < 100 and c9.route.points[1].ETA == 134, "convoy appears later at the planned position (t=134: 13.4 km driven)"
   .. (c9 and string.format(" (z=%.0f, %d points)", c9.units[1].y, #c9.route.points) or ""))
ok(not groups["U5 Bn"] and destroyed["U5 Bn"], "battalion removed when leaving the bubble")
ok(groups["U6 Target"], "strike target stays as long as the attacker is on its way")
me.x, me.z = 260000, 0 run(560)
ok(groups["U5 Bn"] and #groups["U5 Bn"].units == 2, "battalion back - without the destroyed vehicle")
me.x, me.z = 100, 200 run(1300)
local f20 = groups["F20 Colt 1"]
ok(f20 and math.abs(f20.route.points[1].x - 46400) < 100 and #f20.route.points == 3 and #f20.route.points[1].task.params.tasks == 1,
   "flight at the planned position after returning to the bubble, CAP task kept")
groups["F20 Colt 1"] = nil run(1400)
run(2300)
ok(not groups["F20 Colt 1"], "a landed flight does not come back")
-- live commands through the hook: new convoy near the player, then remove it again
DCSFRONT.cmd({ seq = 3, add = { { n = "C30 Convoy", k = "C30", c = 2, cat = 2, r = 74080, g = { name = "C30 Convoy", route = { points = { pt(5000, 0, 0) } }, units = units("C30", 2, 5000, 0) } } }, del = {}, msg = { "Situation 10:00: Gori captured" } })
run(2320)
ok(groups["C30 Convoy"], "live command: new convoy appears in the bubble")
DCSFRONT.cmd({ seq = 4, add = {}, del = { "C30" } })
run(2340)
ok(not groups["C30 Convoy"] and destroyed["C30 Convoy"], "live command: convoy removed and does not come back")
ok(alarms["O40 SAM"] == 2, "IADS: battery goes emitting, target in range and net alive")
fire({ id = 1, initiator = lead, weapon = { isExist = function() return true end, getPoint = function() return { x = 20000, y = 3000, z = 0 } end,
                                            getDesc = function() return { category = 1, missileCategory = 6, guidance = 5, typeName = "AGM_88" } end } })
run(2346)
ok(alarms["O40 SAM"] == 1, "IADS: HARM incoming - radar off")
fire({ id = 8, initiator = obj("O41-1", 0, 90000) })
run(2351)
run(2500)
ok(alarms["O40 SAM"] == 2, "IADS: net gone, back to emitting autonomously")
groups["F30 Jam"] = { units = { { x = 60000, y = 0 } } }               -- jammer 30 km behind the battery, player 30 km in front of it
DCSFRONT.jam = { { n = "F30 Jam", s = 2 } }
run(2510)
ok(alarms["O40 SAM"] == 1, "IADS: jammer - target outside burn-through (16 km), radar off")
me.x, me.z = 20000, 0 run(2520)
ok(alarms["O40 SAM"] == 2, "IADS: target inside burn-through - radar on")
groups["F30 Jam"] = nil me.x, me.z = 100, 200 run(2530)
-- Multiplayer: human leaves F12-2 in flight -> AI replacement flies home, seat to board again, locks
DCSFRONT.mp, DCSFRONT.homes = true, { F12 = { ad = 22, x = 7000, z = 8000, c = 2 } }
local function plane(n, inair, player)
  return { getName = function() return n end, getPoint = function() return { x = 1000, y = 4000, z = 2000 } end, getVelocity = function() return { x = 200, y = 0, z = 0 } end,
           inAir = function() return inair end, getTypeName = function() return "FA-18C_hornet" end, getFuel = function() return 0.5 end,
           getDesc = function() return { fuelMassMax = 4900 } end, getPlayerName = function() return player end, isExist = function() return true end, getLife = function() return 1 end }
end
local u2 = plane("F12-2", true, "Max")
fire({ id = 21, initiator = u2 })
fire({ id = 8, initiator = u2 })                                      -- DCS removes the abandoned machine: no loss
local k = groups["F12-2K"]
ok(k and k.units[1].skill == "High" and k.route.points[2].airdromeId == 22 and k.units[1].payload.fuel == 2450, "AI replacement flies with the remaining fuel to its home airbase")
ok(DCSFRONT.blocked["F12-2"] and not DCSFRONT.blocked["F12-2U"], "old seat locked, re-boarding open")
fire({ id = 21, initiator = plane("F12-3", false, "Moritz") })
ok(not groups["F12-3K"] and not DCSFRONT.blocked["F12-3"], "left on the ground: seat stays free")
fire({ id = 6, initiator = plane("F12-4", true, "Paul") })
fire({ id = 21, initiator = plane("F12-4", true, "Paul") })
ok(not groups["F12-4K"], "exited: no AI replacement")
Unit.getByName = function(n) return groups[n] and plane(n, true) or (n == "F12-1" and lead or nil) end
run(T + 31)
local slot = groups["F12-2U"]
ok(slot and slot.units[1].skill == "Client" and slot.units[1].alt == 4150, "seat to board again at the AI position")
fire({ id = 8, initiator = plane("F12-2U", true) })                   -- the empty seat is replaced: no loss
fire({ id = 15, initiator = plane("F12-2U", true, "Max") })
ok(not groups["F12-2K"] and destroyed["F12-2K"], "player takes over: AI replacement gone")
fire({ id = 8, initiator = plane("F12-2K", true) })                   -- removal of the replacement: no loss
fire({ id = 4, initiator = plane("F12-2U", false, "Max"), place = obj("Kutaisi", 0, 0) })
ok(DCSFRONT.blocked["F12-2U"], "locked after landing")
fire({ id = 12 })

local s = table.concat(out, "\n")
print(s)
local function want(p) if not s:find(p, 1, true) then print("MISSING: " .. p) fail = fail + 1 end end
want("DCSFRONT|tok|START|25200")
want("|SAM|27545|O40|harm") want("|SAM|27550|O40|auto") want("|O40|jam") want("|O40|clear")
want("DCSFRONT|tok|IMPACT|25211|Mk_84|1000|2000|429.0")
want("DCSFRONT|tok|KILL|25212|F12-1|O5-1-r|AGM_88")
want("DCSFRONT|tok|DEAD|25212|O5-1-r|300|400")
want("DCSFRONT|tok|EJECT|25212|F12-1")
want("DCSFRONT|tok|LAND|25212|F12-1|Kutaisi")
want("DCSFRONT|tok|T|25205")
want("DCSFRONT|tok|POS|25265|F12 Enfield 1|100|200|5000")
want("DCSFRONT|tok|END|") want("|WH|25800|22|41500|4,4,7,24=7") want("|WH|27761|22|41500|4,4,7,24=7")
want("DCSFRONT|tok|BRIDGE|25202|500|600|1|")
want("DCSFRONT|tok|SPAWN|25204|C7 Train|4")
want("DCSFRONT|tok|TRAIN|25204|C7 Train|ok|B")
want("DCSFRONT|tok|TRAIN|25204|C8 Train|no track|\n")
want("DCSFRONT|tok|SPAWN|25304|F20 Colt 1|2")
want("DCSFRONT|tok|SPAWN|25304|U6 Target|2")
want("DCSFRONT|tok|OUT|")
want("|U5 Bn|3|")
want("|POS|")
want("|C7 Rail|")
want("DCSFRONT|tok|CMD|27500|3|1|0")
want("DCSFRONT|tok|CMD|27520|4|0|1")
ok(booms == 2, "bridge + runway crater: " .. booms .. " explosions instead of 2")
ok(smokes == 1, "smoke over the wreck")
ok(pushed[1] and pushed[1].n == "U11 Art" and pushed[1].task.id == "FireAtPoint" and pushed[1].task.params.point.x == 15000, "artillery fires at the enemy front")
local tx = table.concat(texts, "\n")
ok(tx:find("2:Overlord: picture, 1 group hostile. Nearest BRA 000 / 50 NM / 20000 ft.", 1, true), "AWACS picture: " .. tx)
ok(tx:find("2:Situation 10:00: Gori captured", 1, true), "situation report through the hook as radio text")
ok(not s:find("AIM_120", 1, true), "air-to-air missile must not be reported as an impact")
ok(not s:find("Foreign", 1, true), "foreign group reported")
ok(not s:find("DEAD|%d+|U5%-1"), "removal when leaving the bubble is no loss")
ok(not s:find("DEAD|%d+|F12%-2|"), "multiplayer: replacing and re-boarding is no loss")
want("|AIHOME|") want("|F12-2|ok") want("|BIRTH|") want("|F12-2|Max") want("|F12-2|Kutaisi")
print(fail == 0 and "ALL OK" or (fail .. " ERRORS"))
os.exit(fail == 0 and 0 or 1)
