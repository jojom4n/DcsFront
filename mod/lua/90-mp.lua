  -- ---------- Multiplayer: the AI flies abandoned machines home, players can take them over again ----------
  -- Human leaves F12-2 in flight -> AI replacement "F12-2K" at the same spot flies to its home airbase (DCSFRONT.homes) and lands;
  -- every 30 s a free player seat "F12-2U" sits at its position. As soon as someone boards, the AI replacement disappears.
  -- ponytail: the replacement flies without weapons (stations would need CLSIDs); whether DCS offers seats at runtime is what the test below shows.
  local heim = {}                     -- "F12-2" -> { t = type, c = country }
  local function plane(nm, c, t, skill, q, v, fuel, h)
    local hdg, spd = math.atan2(v.z, v.x), math.max(120, math.sqrt(v.x ^ 2 + v.z ^ 2))
    local pts = { { x = q.x, y = q.z, alt = q.y, alt_type = "BARO", type = "Turning Point", action = "Turning Point", speed = spd } }
    if h then pts[2] = { x = h.x, y = h.z, alt = 0, alt_type = "BARO", type = "Land", action = "Landing", airdromeId = h.ad, speed = 140 } end
    coalition.addGroup(c, Group.Category.AIRPLANE, { name = nm, task = "CAP", route = { points = pts },
      units = { { name = nm, type = t, skill = skill, x = q.x, y = q.z, alt = q.y, alt_type = "BARO", speed = spd, heading = hdg, psi = -hdg,
                  payload = { pylons = {}, fuel = fuel, flare = 0, chaff = 0, gun = 0 } } } })
  end
  mp[E.S_EVENT_PLAYER_LEAVE_UNIT] = function(o)
    local n = name(o)
    local h = n and not dead[n] and D.homes and D.homes[n:match("^(F%d+)%-%d+$") or ""]
    local okA, air = pcall(o.inAir, o)
    if not (h and okA and air) then return end                      -- on the ground, exited, dead: nothing to replace
    gone[n] = timer.getTime()
    block(n)
    local ok, err = pcall(function()
      local t, q, v = o:getTypeName(), o:getPoint(), o:getVelocity()
      local fuel = (o:getFuel() or 0.5) * ((o:getDesc() or {}).fuelMassMax or 3000)
      plane(n .. "K", h.c, t, "High", q, v, fuel, h)
      heim[n] = { t = t, c = h.c }
      D.blocked[n .. "U"] = nil
    end)
    log("AIHOME", n, ok and "ok" or tostring(err))
    if not ok then gone[n] = nil dead[n] = true log("DEAD", n, pos(o)) end         -- no replacement: machine lost
  end
  mp[E.S_EVENT_BIRTH] = function(o)
    local r, n = raw(o), name(o)
    if not r or r:sub(-1) ~= "U" then return end
    seated[r] = true
    heim[n] = nil
    local k = Group.getByName(n .. "K")
    if k then gone[n] = timer.getTime() k:destroy() end
  end
  timer.scheduleFunction(function(_, t)
    for n, r in pairs(heim) do
      local k = Unit.getByName(n .. "K")
      if not (k and k:isExist()) or D.blocked[n .. "U"] then heim[n] = nil    -- AI landed or shot down
      else
        local q, v = k:getPoint(), k:getVelocity()
        seated[n .. "U"] = nil
        local ok, err = pcall(plane, n .. "U", r.c, r.t, "Client", { x = q.x, y = q.y + 150, z = q.z }, v, (k:getFuel() or 0.5) * ((k:getDesc() or {}).fuelMassMax or 3000))
        if not ok then env.error("DCSFRONT slot " .. n .. ": " .. tostring(err)) end
      end
    end
    return t + 30
  end, nil, timer.getTime() + 30)

  log("START")
end
