  -- Airbase stocks (DCSFRONT.wh = { [airbase ID] = { wsType, … } }): report remaining fuel (kg) and weapons, every 10 min and at mission end
  local function whlog()
    if not D.wh then return end
    for _, ab in ipairs(world.getAirbases() or {}) do
      pcall(function()
        local ws = D.wh[ab:getID()]
        if not ws then return end
        local wh, n = ab:getWarehouse(), {}
        for _, t in ipairs(ws) do n[#n + 1] = table.concat(t, ",") .. "=" .. wh:getItemCount(t) end
        log("WH", ab:getID(), f0(wh:getLiquidAmount(0)), table.concat(n, ";"))
      end)
    end
  end
  timer.scheduleFunction(function(_, t) whlog() return t + 600 end, nil, timer.getTime() + 600)

  -- Track bombs, rockets and air-to-ground missiles: last point before they vanish = impact (bridges, runways)
  local shots, harms, lost = {}, {}, {}   -- impacts; radar missiles in flight (IADS); destroyed group keys (early-warning network)
  local function track(wpn)
    local ok, d = pcall(wpn.getDesc, wpn)
    if not ok or not d then return end
    if d.guidance == 5 then harms[#harms + 1] = wpn end                       -- Weapon.GuidanceType.RADAR_PASSIVE: HARM & Co.
    local c, mc = d.category, d.missileCategory
    if c == 3 or c == 2 or (c == 1 and (mc == 4 or mc == 5 or mc == 6)) then
      shots[#shots + 1] = { w = wpn, t = d.typeName or "?", m = (d.warhead and d.warhead.explosiveMass) or 0 }
    end
  end
  timer.scheduleFunction(function(_, t)
    for i = #shots, 1, -1 do
      local s = shots[i]
      local ok, p = pcall(function() return s.w:isExist() and s.w:getPoint() end)
      if ok and p then s.p = p
      else
        if s.p then log("IMPACT", s.t, f0(s.p.x), f0(s.p.z), string.format("%.1f", s.m)) end
        table.remove(shots, i)
      end
    end
    return t + 0.2
  end, nil, timer.getTime() + 1)

  local E = world.event
  local H = {}
  function H:onEvent(e)
    local ok, err = pcall(function()
      local id, o = e.id, e.initiator
      if id == E.S_EVENT_DEAD or id == E.S_EVENT_CRASH or id == E.S_EVENT_UNIT_LOST then
        local n, r = name(o), raw(o)
        local skip = n and ((quiet[key(n)] and timer.getTime() - quiet[key(n)] < 5) or (gone[n] and timer.getTime() - gone[n] < 10)
          or (r:sub(-1) == "U" and not seated[r]))                                    -- an empty seat to board again is not an aircraft
        if n and not skip then dead[n] = true lost[key(n)] = true block(n) log("DEAD", n, pos(o)) end
      elseif id == E.S_EVENT_KILL then log("KILL", name(o) or "?", name(e.target) or "?", e.weapon_name or "?")
      elseif id == E.S_EVENT_EJECTION or id == E.S_EVENT_PILOT_DEAD then
        local n = name(o)
        if n then dead[n] = true end                                                -- aircraft without a pilot: no AI replacement
        log(id == E.S_EVENT_EJECTION and "EJECT" or "PILOTDEAD", n or "?")
      elseif id == E.S_EVENT_TAKEOFF then log("TAKEOFF", name(o) or "?")
      elseif id == E.S_EVENT_LAND then
        local p = o and o:getPoint()
        log("LAND", name(o) or "?", raw(e.place) or "", p and f0(p.x) or "", p and f0(p.z) or "")
        if name(o) and e.place then block(name(o)) end                              -- helicopter in the field: the seat stays free
      elseif id == E.S_EVENT_SHOT and e.weapon then track(e.weapon)
      elseif id == E.S_EVENT_MISSION_END then whlog() log("END")
      elseif o and (id == E.S_EVENT_BIRTH or id == E.S_EVENT_PLAYER_LEAVE_UNIT) then
        local okp, pn = pcall(o.getPlayerName, o)
        if okp and pn then
          log(id == E.S_EVENT_BIRTH and "BIRTH" or "LEAVE", name(o) or "?", pn)
          if D.mp and mp[id] then mp[id](o) end
        end
      end
    end)
    if not ok then env.error("DCSFRONT " .. tostring(err)) end
  end
  world.addEventHandler(H)

  -- Blow up bridges already destroyed in the campaign (DCSFRONT.bridges) in DCS too. Position from map data: look for a bridge object within 600 m.
  -- BRIDGE x z hits [nearby object types when no bridge was recognised]
  timer.scheduleFunction(function()
    for _, b in ipairs(D.bridges or {}) do
      local p = { x = b.x, y = land.getHeight({ x = b.x, y = b.z }), z = b.z }
      local hit, seen = 0, {}
      world.searchObjects(Object.Category.SCENERY, { id = world.VolumeType.SPHERE, params = { point = p, radius = 600 } }, function(o)
        local ok, t = pcall(o.getTypeName, o)
        t = ok and t and t:lower() or ""
        if t:find("bridge") or t:find("^most") then trigger.action.explosion(o:getPoint(), 2000) hit = hit + 1
        elseif #seen < 8 then seen[#seen + 1] = t end
        return true
      end)
      log("BRIDGE", f0(b.x), f0(b.z), hit, hit == 0 and table.concat(seen, ",") or "")
    end
  end, nil, timer.getTime() + 2)

  -- Freight train: put the real train on the next track and remove the replacement trucks; if that fails, the trucks stay.
  -- Result "ok"|"no track"|"error" + format: A = one train with a wagon list, B = loco + wagons as units.
  local function train(t, x, z)
    local cat = Group.Category.TRAIN or 4
    local ax, az = land.getClosestPointOnRoads("railroads", x, z)
    local bx, bz = land.getClosestPointOnRoads("railroads", t.tx, t.tz)
    if not ax or not bx or (ax - x) ^ 2 + (az - z) ^ 2 > 3000 ^ 2 then return "no track" end
    local hdg = math.atan2(bz - az, bx - ax)
    local function pt(px, pz) return { x = px, y = pz, alt = 0, type = "On Railroads", action = "On Railroads", speed = 16.7 } end
    local cars = { "Locomotive" }
    for i = 1, t.n do cars[#cars + 1] = (i % 3 == 0) and "Coach a tank blue" or "Coach cargo" end
    local gname = "C" .. t.id .. " Rail"
    local forms = { A = { { type = "Train", name = "C" .. t.id .. "-1/1-x", x = ax, y = az, heading = hdg, skill = "Average", wagons = { wagons = cars } } }, B = {} }
    for i, c in ipairs(cars) do
      forms.B[i] = { type = c, name = "C" .. t.id .. "-" .. i .. "/" .. #cars .. "-x", x = ax - math.cos(hdg) * 25 * (i - 1), y = az - math.sin(hdg) * 25 * (i - 1), heading = hdg, skill = "Average" }
    end
    for _, f in ipairs({ "A", "B" }) do
      pcall(coalition.addGroup, t.c, cat, { name = gname, task = "Ground Nothing", route = { points = { pt(ax, az), pt(bx, bz) } }, units = forms[f] })
      local g = Group.getByName(gname)
      if g and g:isExist() and g:getSize() > 0 then
        local old = Group.getByName(t.g)
        if old then quiet[key(t.g)] = timer.getTime() old:destroy() end
        return "ok", f, gname
      end
    end
    return "error"
  end

