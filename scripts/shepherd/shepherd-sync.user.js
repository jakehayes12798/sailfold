// ==UserScript==
// @name         Sailfold Shepherd sync
// @description  Saves the visits, weights and vaccines your signed-in Shepherd pet portal shows into one file for Sailfold.
// @version      1.0.2
// @match        https://petportal.vet/*
// @grant        none
// @noframes
// ==/UserScript==

// Runs only in the owner's own signed-in browser. It never reads or types a login, calls no clinic API and sends nothing anywhere:
// it reads pages the owner can already see and, after the owner confirms a preview, saves one local file.
(() => {
  'use strict';

  // What the portal pages are expected to look like. It has not been checked against the live portal, so a first run may stop with
  // "not found". Change the selectors and words here; the script saves nothing until every page matches.
  const LAYOUT = {
    petLink: 'a[href]',
    petPath: /\/pets\/(?!new$|add$)[^/]+\/?$/i,
    petName: 'h1',
    heading: 'h1,h2,h3,h4,h5,h6,[role="heading"]',
    loadMore: /^load more$/i,
    // The whole of an element's text, so a note that merely contains "no" and "visit" is not read as an empty section.
    empty: /^(there (are|is) )?no ([a-z]+ ){0,3}(records?|vaccines?|vaccinations?|weights?|visits?|history)( (yet|found|recorded|available|on file|to show))?[.!]?$/i,
    sections: {
      vaccinations: {
        title: /^(vaccines?|vaccinations?|vaccine history|vaccination history)( \(\d+\))?$/i,
        columns: {
          vaccine: ['vaccine', 'vaccination', 'name'],
          date: ['date', 'date given', 'given', 'administered'],
          nextDueOn: ['due', 'due date', 'next due', 'expires'],
          manufacturer: ['manufacturer'],
          lotNumber: ['lot', 'lot number', 'lot #'],
        },
        required: ['vaccine', 'date'],
      },
      weights: {
        title: /^(weights?|weight history)( \(\d+\))?$/i,
        columns: { date: ['date'], weight: ['weight'] },
        required: ['date', 'weight'],
      },
      visits: {
        title: /^(visits?|visit history|medical history|service history)( \(\d+\))?$/i,
        columns: {
          date: ['date', 'visit date'],
          summary: ['description', 'service', 'services', 'item'],
          reason: ['reason'],
          clinic: ['clinic', 'location', 'hospital'],
        },
        required: ['date'],
      },
    },
  };

  const MONTHS = ['jan', 'feb', 'mar', 'apr', 'may', 'jun', 'jul', 'aug', 'sep', 'oct', 'nov', 'dec'];
  const UNITS = /^(\d+(?:\.\d+)?)\s*(kg|kgs|kilograms?|g|grams?|lb|lbs|pounds?|oz|ounces?)\.?$/i;

  class LayoutError extends Error {}

  const fail = (what, where) => {
    throw new LayoutError(
      `${what} was not found on ${where}. Nothing was saved. Next step: check you are signed in and on the page that lists your pets; ` +
        'if the portal changed, update LAYOUT in shepherd-sync.user.js.',
    );
  };

  // A section that shows a date is not empty, whatever else it says.
  const HAS_DATE = /\d{4}-\d{2}-\d{2}|\d{1,2}\/\d{1,2}\/\d{4}|(jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.? \d{1,2},? \d{4}/i;

  const text = (element) => (element?.textContent ?? '').replace(/\s+/g, ' ').trim();
  const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
  const isShown = (element) => !element.closest('[hidden],[aria-hidden="true"]') && element.style.display !== 'none';

  function toDate(value, where) {
    let year, month, day, match;
    if ((match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value))) [, year, month, day] = match.map(Number);
    else if ((match = /^(\d{1,2})\/(\d{1,2})\/(\d{4})$/.exec(value))) [, month, day, year] = match.map(Number);
    else if ((match = /^([A-Za-z]{3,9})\.? (\d{1,2}),? (\d{4})$/.exec(value))) {
      month = MONTHS.indexOf(match[1].slice(0, 3).toLowerCase()) + 1;
      day = Number(match[2]);
      year = Number(match[3]);
    }
    const date = new Date(Date.UTC(year, month - 1, day));
    if (!month || date.getUTCMonth() !== month - 1 || date.getUTCDate() !== day) fail(`A readable date (saw '${value}')`, where);
    return date.toISOString().slice(0, 10);
  }

  function findSection(doc, key, where) {
    const section = LAYOUT.sections[key];
    const headings = [...doc.querySelectorAll(LAYOUT.heading)].filter((h) => section.title.test(text(h)) && isShown(h));
    if (headings.length !== 1) fail(`Exactly one ${key} heading (found ${headings.length})`, where);
    const container = headings[0].closest('section') ?? headings[0].parentElement;
    const others = [...container.querySelectorAll(LAYOUT.heading)].filter((h) =>
      Object.values(LAYOUT.sections).some((s) => s !== section && s.title.test(text(h))),
    );
    if (others.length) fail(`A separate block for ${key}`, where);
    return container;
  }

  function tableRows(table) {
    return [...table.querySelectorAll('tr')].filter((row) => {
      const cells = row.querySelectorAll('td');
      return cells.length > 1 || (cells.length === 1 && !LAYOUT.empty.test(text(row)));
    });
  }

  // Every table, such as one per year, not only the first.
  const dataRows = (container) => [...container.querySelectorAll('table')].flatMap(tableRows);

  function readRows(table, key, where) {
    const { columns, required } = LAYOUT.sections[key];
    const rows = tableRows(table);
    if (!rows.length) return [];
    const headers = [...table.querySelectorAll('th')].map((h) => text(h).toLowerCase());
    const index = Object.fromEntries(
      Object.entries(columns).map(([field, names]) => [field, headers.findIndex((h) => names.includes(h))]),
    );
    for (const field of required) if (index[field] < 0) fail(`The ${key} column '${columns[field][0]}'`, where);
    return rows.map((row) => {
      const cells = [...row.querySelectorAll('td')];
      if (cells.length !== headers.length) fail(`A ${key} row with ${headers.length} cells (saw ${cells.length})`, where);
      const record = {};
      for (const [field, column] of Object.entries(index)) {
        const value = column < 0 ? '' : text(cells[column]);
        if (value && !/^(-|–|—|n\/a)$/i.test(value)) record[field] = value;
      }
      for (const field of required) if (!record[field]) fail(`A ${field} in every ${key} row`, where);
      return record;
    });
  }

  function readSection(doc, key, where) {
    const container = findSection(doc, key, where);
    const records = [...container.querySelectorAll('table')].flatMap((table) => readRows(table, key, where));
    if (records.length) return records;
    // Each element on its own: a heading's text runs into the next one, so "VaccinesNo records" would not match.
    const saysEmpty = [...container.querySelectorAll('*')].some((e) => isShown(e) && LAYOUT.empty.test(text(e)));
    if (!saysEmpty || HAS_DATE.test(text(container))) fail(`Any ${key} rows or a "no records" message`, where);
    return [];
  }

  function parsePet(doc, where = 'the pet page') {
    const names = [...doc.querySelectorAll(LAYOUT.petName)].filter(isShown);
    if (names.length !== 1 || !text(names[0])) fail("The pet's name", where);
    const name = text(names[0]);

    const vaccinations = readSection(doc, 'vaccinations', where).map((r) => ({
      ...r,
      date: toDate(r.date, where),
      ...(r.nextDueOn && { nextDueOn: toDate(r.nextDueOn, where) }),
    }));
    const weights = readSection(doc, 'weights', where).map((r) => {
      const match = UNITS.exec(r.weight);
      if (!match) fail(`A weight with a unit (saw '${r.weight}')`, where);
      return { date: toDate(r.date, where), value: Number(match[1]), unit: match[2].toLowerCase() };
    });
    // The portal lists one line per service. Sailfold keeps one visit per date, so the lines of a visit are joined.
    const visits = new Map();
    for (const r of readSection(doc, 'visits', where)) {
      if (!r.summary && !r.reason) fail('A description or reason in every visits row', where);
      const date = toDate(r.date, where);
      const key = JSON.stringify([date, r.clinic ?? '', r.reason ?? '']);
      const visit = visits.get(key) ?? { date, ...(r.clinic && { clinic: r.clinic }), ...(r.reason && { reason: r.reason }) };
      if (r.summary) visit.summary = visit.summary ? `${visit.summary}; ${r.summary}` : r.summary;
      visits.set(key, visit);
    }
    return { name, visits: [...visits.values()], weights, vaccinations };
  }

  async function waitFor(read, { timeout = 30000, interval = 750 } = {}) {
    const end = Date.now() + timeout;
    let previous;
    let error;
    do {
      try {
        // Two equal reads in a row, so a page that is still filling in is not taken as complete.
        const value = read();
        const seen = JSON.stringify(value);
        if (seen === previous) return value;
        previous = seen;
        error = undefined;
      } catch (e) {
        if (!(e instanceof LayoutError)) throw e;
        previous = undefined;
        error = e;
      }
      await sleep(interval);
    } while (Date.now() < end);
    throw error ?? new LayoutError('A page that stops changing was not found. Nothing was saved. Next step: run the script again.');
  }

  async function loadAll(getScope, count, where, options = {}) {
    const { timeout = 30000, interval = 250 } = options;
    for (let clicks = 0; clicks <= 500; clicks++) {
      const button = [...getScope().querySelectorAll('button,a,[role="button"]')].find(
        (b) => LAYOUT.loadMore.test(text(b)) && isShown(b),
      );
      if (!button) return;
      const before = count();
      button.click();
      const end = Date.now() + timeout;
      while (count() <= before) {
        if (Date.now() > end) fail('More entries after "Load more"', where);
        await sleep(interval);
      }
    }
    fail('The end of "Load more"', where);
  }

  function petUrls(doc, base) {
    const urls = [...doc.querySelectorAll(LAYOUT.petLink)]
      .map((a) => new URL(a.getAttribute('href'), base))
      .filter((u) => u.origin === new URL(base).origin && LAYOUT.petPath.test(u.pathname))
      .map((u) => u.origin + u.pathname.replace(/\/$/, ''));
    return [...new Set(urls)];
  }

  // Reads every pet. Any missing piece throws before a result exists, so a partial file can never be saved.
  async function collect(listDocument, base, openPet, options) {
    const where = 'the pet list';
    await waitFor(() => (petUrls(listDocument, base).length ? true : fail('A link to any pet', where)), options);
    await loadAll(() => listDocument, () => petUrls(listDocument, base).length, where, options);
    const pets = [];
    for (const [i, url] of petUrls(listDocument, base).entries()) {
      const page = `pet page ${i + 1}`;
      const doc = await openPet(url);
      await waitFor(() => Object.keys(LAYOUT.sections).map((key) => findSection(doc, key, page).textContent), options);
      for (const key of Object.keys(LAYOUT.sections))
        await loadAll(
          () => findSection(doc, key, page),
          () => dataRows(findSection(doc, key, page)).length,
          page,
          options,
        );
      const pet = await waitFor(() => parsePet(doc, page), options);
      if ([...doc.querySelectorAll('button,a,[role="button"]')].some((b) => LAYOUT.loadMore.test(text(b)) && isShown(b)))
        fail('A known section for every "Load more" button', page);
      pets.push(pet);
    }
    return { source: 'shepherd-pet-portal', version: 1, pets };
  }

  const count = (list, noun) => `${list.length} ${noun}${list.length === 1 ? '' : 's'}`;

  function preview(data) {
    return data.pets.flatMap((pet) => [
      `${pet.name}: ${count(pet.visits, 'visit')}, ${count(pet.weights, 'weight')}, ${count(pet.vaccinations, 'vaccination')}`,
      ...pet.visits.map((v) => `  visit ${[v.date, v.clinic, v.reason, v.summary].filter(Boolean).join(', ')}`),
      ...pet.weights.map((w) => `  weight ${w.date}, ${w.value} ${w.unit}`),
      ...pet.vaccinations.map((v) =>
        `  vaccination ${[v.date, v.vaccine, v.nextDueOn && `next due ${v.nextDueOn}`, v.manufacturer, v.lotNumber && `lot ${v.lotNumber}`].filter(Boolean).join(', ')}`,
      ),
    ]);
  }

  // Tags, common roles and whether there is a test id: no text, links, ids, class names or other attribute values, because a
  // portal can build those from record names. It shows why a page did not match without showing records.
  const ROLES = /^(article|button|cell|columnheader|dialog|grid|gridcell|group|heading|link|list|listitem|main|navigation|none|presentation|region|row|rowgroup|rowheader|tab|table|tablist|tabpanel)$/;

  function outline(element, depth = 0) {
    if (/^(script|style|svg)$/i.test(element.localName)) return [];
    const role = element.getAttribute('role');
    const marks = (role && ROLES.test(role) ? `[role=${role}]` : '') + (element.hasAttribute('data-testid') ? '[data-testid]' : '');
    return [
      `${'  '.repeat(depth)}${element.localName}${marks}`,
      ...[...element.children].flatMap((child) => outline(child, depth + 1)),
    ];
  }

  if (globalThis.__SAILFOLD_TEST__) {
    globalThis.ShepherdSync = { LayoutError, parsePet, collect, preview, outline, petUrls };
    return;
  }

  function save(name, content) {
    const link = document.createElement('a');
    link.href = URL.createObjectURL(new Blob([content], { type: 'application/json' }));
    link.download = name;
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 1000);
  }

  function dialog(message, actions) {
    const box = document.createElement('div');
    box.style.cssText =
      'position:fixed;inset:5%;z-index:2147483647;background:#fff;color:#000;border:2px solid #333;padding:16px;overflow:auto';
    const body = document.createElement('pre');
    body.style.whiteSpace = 'pre-wrap';
    body.textContent = message;
    box.append(body);
    for (const [label, run] of [...actions, ['Cancel', () => {}]]) {
      const button = document.createElement('button');
      button.textContent = label;
      button.style.marginRight = '8px';
      button.onclick = () => {
        box.remove();
        run();
      };
      box.append(button);
    }
    document.body.append(box);
  }

  async function run(button) {
    // Opened from the click itself, or the browser blocks it. Each pet page is read from this window.
    const reader = window.open('about:blank', 'sailfold-shepherd', 'width=900,height=700');
    if (!reader) {
      dialog('The browser blocked the reading window. Next step: allow pop-ups for this site and click the button again.', []);
      return;
    }
    button.disabled = true;
    button.textContent = 'Reading pets…';
    let lastPage = document;
    const openPet = async (url) => {
      reader.location.href = 'about:blank';
      await waitFor(() => reader.location.href === 'about:blank' || fail('A blank reading window', url), { interval: 100 });
      reader.location.href = url;
      await waitFor(
        () => (reader.location.href !== 'about:blank' && reader.document.readyState === 'complete') || fail('A loaded page', 'the portal'),
      );
      lastPage = reader.document;
      return reader.document;
    };
    try {
      const data = await collect(document, location.href, openPet);
      reader.close();
      dialog(`Check this against the portal before saving.\n\n${preview(data).join('\n')}`, [
        ['Save file', () => save(`shepherd-portal-${new Date().toISOString().slice(0, 10)}.json`, JSON.stringify(data, null, 2))],
      ]);
    } catch (error) {
      const page = outline(lastPage.body).join('\n');
      reader.close();
      dialog(`${error.message}\n\nRead a saved outline before you share it.`, [['Save page outline (no page text)', () => save('shepherd-outline.txt', page)]]);
    } finally {
      button.disabled = false;
      button.textContent = 'Save records for Sailfold';
    }
  }

  const button = document.createElement('button');
  button.textContent = 'Save records for Sailfold';
  button.style.cssText = 'position:fixed;right:16px;bottom:16px;z-index:2147483647;padding:10px';
  button.onclick = () => run(button);
  document.body.append(button);
})();
