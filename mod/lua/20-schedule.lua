  -- ---------- Schedule + bubble ----------
  -- DCSFRONT.spawn: { n = group, k = "F12"/"U5"/"O7"/"C9", c = country, cat = 0 aircraft / 2 ground / 3 ship, r = bubble radius m, dep = target key, g = group as in the editor }
  -- Planned position from the waypoint ETAs. If a group appears later than planned, the script puts it there and drops the waypoints it has passed.
  local S = D.spawn or {}
  local byKey, trains = {}, {}
  for _, t in ipairs(D.trains or {}) do trains[t.g] = t end
  for _, e in ipairs(S) do byKey[e.k] = e e.train = e.train or trains[e.n] e.base = e.n end
  local function copy(t)
    if type(t) ~= "table" then return t end
    local r = {}
    for k, v in pairs(t) do r[k] = copy(v) end
    return r
  end

  -- x, z, altitude, index of the last passed point; nil = not there yet, nil + true = flight over
  local function plan(e, t)
    local p = e.g.route.points
    if e.cat < 2 and t < (p[1].ETA or 0) then return nil end
    for i = 1, #p - 1 do
      local a, b = p[i], p[i + 1]
      if t < (b.ETA or 0) then
        local f = b.ETA > (a.ETA or 0) and math.max(0, (t - (a.ETA or 0)) / (b.ETA - (a.ETA or 0))) or 0
        return a.x + (b.x - a.x) * f, a.y + (b.y - a.y) * f, (a.alt or 0) + ((b.alt or 0) - (a.alt or 0)) * f, i
      end
    end
    if e.cat < 2 then return nil, nil, nil, nil, true end
    return p[#p].x, p[#p].y, 0, #p
  end

  local function spawn(e, t)
    local x, z, alt, i = plan(e, t)
    if not x then return end
    local g = copy(e.g)
    local p = g.route.points
    if t > (p[1].ETA or 0) + 30 then
      local np = copy(p[i])
      np.x, np.y, np.alt, np.ETA = x, z, alt, t
      if e.cat < 2 then
        np.type, np.action = "Turning Point", "Turning Point"
        local tasks = np.task.params.tasks                  -- tasks of the passed point plus the standing tasks from start (CAP, tanker, AWACS)
        if i > 1 then for _, tk in ipairs(p[1].task.params.tasks or {}) do tasks[#tasks + 1] = copy(tk) end end
        for k, tk in ipairs(tasks) do tk.number = k end
      end
      local pts = { np }
      for j = i + 1, #p do pts[#pts + 1] = p[j] end
      g.route.points = pts
      local nx = pts[2] or np
      local hdg = math.atan2(nx.y - z, nx.x - x)
      local ux, uy = g.units[1].x, g.units[1].y
      for _, u in ipairs(g.units) do
        u.x, u.y = x + u.x - ux, z + u.y - uy
        if e.cat < 2 then u.alt, u.heading, u.psi = alt, hdg, -hdg end
      end
      g.x, g.y = x, z
    end
    local alive = {}
    for _, u in ipairs(g.units) do if not dead[u.name] then alive[#alive + 1] = u end end
    if #alive == 0 then e.done = true return end
    g.units = alive
    local ok, err = pcall(coalition.addGroup, e.c, e.cat, g)
    if not ok or not Group.getByName(e.n) then env.error("DCSFRONT spawn " .. e.n .. ": " .. tostring(err)) e.done = true return end
    e.live, e.on = true, nil
    log("SPAWN", e.n, #alive)
    if e.train then
      local tok, res, form, gname = pcall(train, e.train, x, z)
      log("TRAIN", e.base, tok and res or "error", tok and (form or "") or tostring(res))
      if tok and gname then e.n = gname end
    end
    return #alive
  end

  local function out(e, t)
    local gr = Group.getByName(e.n)
    e.live = false
    if not gr or not gr:isExist() then e.done = true return end
    local n, px, pz = 0, "0", "0"
    for _, u in ipairs(gr:getUnits() or {}) do
      if u:isExist() and u:getLife() > 0 then n = n + 1 if n == 1 then px, pz = pos(u) end end
    end
    quiet[e.k] = t
    log("OUT", e.n, n, px, pz)
    gr:destroy()
    e.n = e.base
  end

