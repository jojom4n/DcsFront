// The same frontend can be a second-screen companion: no map, just the flight and the war.
export const companion = new URLSearchParams(location.search).get('companion') === '1';
