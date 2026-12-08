  -- IADS (Skynet principle): batteries (iads = range) stay dark until a target is within range and in sight and their network is alive
  -- (net = early-warning radars/AWACS that cover them according to the campaign). Without a network they act autonomously: radar on, as DCS usually does.
  -- Radar missiles incoming: batteries within 30 km shut down for 1-2 min with 60 % probability (no target for the HARM, but they do not shoot either).
  local function emit(gr, on)
    pcall(gr.enableEmission, gr, on)
    pcall(function() gr:getController():setOption(AI.Option.Ground.id.ALARM_STATE, on and AI.Option.Ground.val.ALARM_STATE.RED or AI.Option.Ground.val.ALARM_STATE.GREEN) end)
  end
  -- Jammers (campaign flights "Jammer", D.jam) within 120 km: a battery only sees inside its burn-through distance (40 % of its range)
  timer.scheduleFunction(function(_, t)
    local hp, air, jams = {}, {}, {}
    for _, j in ipairs(D.jam or {}) do
      local g = Group.getByName(j.n)
      local p = g and g:isExist() and lead(g)
      if p then jams[#jams + 1] = { s = j.s, p = p } end
    end
    for i = #harms, 1, -1 do
      local ok, p = pcall(function() return harms[i]:isExist() and harms[i]:getPoint() end)
      if ok and p then hp[#hp + 1] = { w = harms[i], p = p } else table.remove(harms, i) end
    end
    local function foes(s)                                     -- aircraft/helicopters of the opposite side in the air, once per tick
      if not air[s] then
        air[s] = {}
        for _, cat in ipairs({ 0, 1 }) do
          for _, g in ipairs(coalition.getGroups(3 - s, cat) or {}) do
            for _, u in ipairs(g:getUnits() or {}) do
              local ok, p = pcall(function() return u:isExist() and u:inAir() and u:getPoint() end)
              if ok and p then air[s][#air[s] + 1] = p end
            end
          end
        end
      end
      return air[s]
    end
    for _, e in ipairs(S) do
      local gr = e.live and (e.iads or 0) > 0 and Group.getByName(e.n)
      local c = gr and gr:isExist() and lead(gr)
      if c then
        e.seen = e.seen or {}
        for _, h in ipairs(hp) do
          if not e.seen[h.w] and (h.p.x - c.x) ^ 2 + (h.p.z - c.z) ^ 2 < 9e8 then
            e.seen[h.w] = true
            if math.random() < 0.6 then e.dark = t + 60 + math.random(60) log("SAM", e.k, "harm") end
          end
        end
        local net = false
        for _, k in ipairs(e.net or {}) do if not lost[k] then net = true end end
        if not net and #(e.net or {}) > 0 and not e.auto then e.auto = true log("SAM", e.k, "auto") end
        local side, jam = coalition.getCountryCoalition(e.c), false
        for _, j in ipairs(jams) do if j.s ~= side and (j.p.x - c.x) ^ 2 + (j.p.z - c.z) ^ 2 < 1.44e10 then jam = true break end end
        if jam ~= (e.jam or false) then e.jam = jam log("SAM", e.k, jam and "jam" or "clear") end
        local on = not net and not jam
        if (e.dark or 0) > t then on = false
        elseif net or jam then
          local eye, r = { x = c.x, y = c.y + 20, z = c.z }, e.iads * (jam and 0.4 or 1.15)
          for _, p in ipairs(foes(side)) do
            if (p.x - c.x) ^ 2 + (p.z - c.z) ^ 2 < r ^ 2 and land.isVisible(eye, p) then on = true break end
          end
        end
        if e.on ~= on then e.on = on emit(gr, on) end
      end
    end
    return t + 5
  end, nil, timer.getTime() + 5)

