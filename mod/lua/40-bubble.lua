  local pl = {}                                              -- all humans (multiplayer: every client seat): x, y, z, g = group ID
  local function near(x, z, r)
    if not x then return false end
    for _, q in ipairs(pl) do if (x - q.x) ^ 2 + (z - q.z) ^ 2 < r * r then return true end end
    return false
  end
  local function players()
    local now = {}
    for _, u in ipairs(coalition.getPlayers(D.side or 2) or {}) do
      if u:isExist() then local q = u:getPoint() now[#now + 1] = { x = q.x, y = q.y, z = q.z, g = u:getGroup():getID(), u = u } pcall(kmenu, u) end
    end
    local me = #now == 0 and Unit.getByName(D.player or "")
    if me and me:isExist() then local q = me:getPoint() now[1] = { x = q.x, y = q.y, z = q.z, u = me } pcall(kmenu, me) end
    if #now > 0 then pl = now end                            -- nobody aboard (dead, exited): keep the last known position
  end
  local function lead(gr)
    for _, u in ipairs(gr:getUnits() or {}) do if u:isExist() then return u:getPoint() end end
  end
  local function dist(x, z)                                  -- distance to the nearest human
    local m
    for _, q in ipairs(pl) do local d = (x - q.x) ^ 2 + (z - q.z) ^ 2 if not m or d < m then m = d end end
    return m and math.sqrt(m)
  end
  -- Bubble: nearest first (measured against its own radius), budgets for air (AI aircraft) and ground (vehicles, ships) kept apart
  timer.scheduleFunction(function(_, t)
    players()
    if #pl == 0 then return t + 10 end
    local n, cap = { [true] = 0, [false] = 0 }, { [true] = D.maxAir or 40, [false] = D.max or 300 }   -- true = Luft
    for _, e in ipairs(S) do
      if e.live then
        local gr = Group.getByName(e.n)
        local p = gr and gr:isExist() and lead(gr)
        if not p then e.live, e.done = false, true          -- destroyed or gone after landing
        elseif not (e.pin and t < e.pin) and not near(p.x, p.z, e.r * 1.25) then out(e, t)
        else n[e.cat < 2] = n[e.cat < 2] + gr:getSize() end
      end
    end
    local want = {}
    for _, e in ipairs(S) do
      if not e.live and not e.done then
        local x, z, _, _, gone = plan(e, t)
        if gone then e.done = true
        elseif x then
          local d = dist(x, z)
          if d and d < e.r then want[#want + 1] = { e = e, f = d / e.r } end
        end
      end
    end
    table.sort(want, function(a, b) return a.f < b.f end)
    for _, c in ipairs(want) do
      local e = c.e
      local air = e.cat < 2
      if not e.live and n[air] < cap[air] then
        n[air] = n[air] + (spawn(e, t) or 0)
        local d = e.live and e.dep and byKey[e.dep]        -- the strike target comes along as long as the attacker is on its way
        if d and not d.done then
          if not d.live then n[d.cat < 2] = n[d.cat < 2] + (spawn(d, t) or 0) end
          local p = e.g.route.points
          d.pin = math.max(d.pin or 0, p[#p].ETA or 0)
        end
      end
    end
    return t + 10
  end, nil, timer.getTime() + 4)

  -- Traces of the war: smoke (burning wrecks, depots, fighting on the front), runway craters on damaged airbases
  timer.scheduleFunction(function()
    for _, s in ipairs(D.smoke or {}) do
      pcall(trigger.action.effectSmokeBig, { x = s.x, y = land.getHeight({ x = s.x, y = s.z }), z = s.z }, s.p, 0.8)
    end
    for _, c in ipairs(D.craters or {}) do
      trigger.action.explosion({ x = c.x, y = land.getHeight({ x = c.x, y = c.z }), z = c.z }, 300)
    end
  end, nil, timer.getTime() + 3)

  -- Artillery inside the bubble fires at the enemy front every 5 min (then carries on as planned)
  timer.scheduleFunction(function(_, t)
    for _, e in ipairs(S) do
      local gr = e.live and e.fire and Group.getByName(e.n)
      if gr and gr:isExist() then
        pcall(function() gr:getController():pushTask({ id = "FireAtPoint", params = { point = { x = e.fire.x, y = e.fire.z }, radius = 300, expendQty = 6, expendQtyEnabled = true } }) end)
      end
    end
    return t + 300
  end, nil, timer.getTime() + 60)

