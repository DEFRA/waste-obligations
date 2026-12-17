import assert from "node:assert/strict";
import { test } from "node:test";
import "./test-support.mjs";
import { mappingNamed } from "./test-support.mjs";
import * as prns from "./journey-prns.mjs";
import * as prnMappings from "./prn-mappings.mjs";

test("the producer search mapping lists every awaiting PRN and sorts newest first by default", () => {
  const search = mappingNamed(prnMappings.prnMappings, "journey-producer-prns.json");

  assert.equal(search.Response.BodyAsJson.totalItems, 12);
  assert.equal(search.Response.BodyAsJson.items[0].prnNumber, "PRN123");
  assert.equal(search.Response.BodyAsJson.items.at(-1).prnNumber, "PRN882");
});

test("the aluminium filter returns only the aluminium PRNs", () => {
  const filtered = mappingNamed(prnMappings.prnMappings, "journey-producer-prns-filter-awaiting-aluminium.json");

  assert.deepEqual(
    filtered.Response.BodyAsJson.items.map((prn) => prn.prnNumber).sort(),
    ["PRN123", "PRN130"],
  );
});

test("the compliance search mapping lists all nine awaiting notes, the expired PERN last", () => {
  const search = mappingNamed(prnMappings.prnMappings, "journey-compliance-scheme-prns.json");

  assert.equal(search.Response.BodyAsJson.totalItems, 9);
  assert.equal(search.Response.BodyAsJson.items.at(-1).prnNumber, "PERN883");
});

test("every note the compliance search lists can be opened on its own", () => {
  const search = mappingNamed(prnMappings.prnMappings, "journey-compliance-scheme-prns.json");
  const singleReads = new Set(
    prnMappings.prnMappings
      .map(([, mapping]) => mapping.Request?.Path?.Matchers?.[0]?.Pattern)
      .filter((path) => typeof path === "string" && path.startsWith("/api/v1/prn/"))
      .map((path) => path.slice("/api/v1/prn/".length)),
  );

  for (const prn of search.Response.BodyAsJson.items) {
    assert.ok(singleReads.has(prn.externalId), `${prn.prnNumber} has no single-PRN mapping`);
  }
});

test("every PRN mapping file name is unique", () => {
  const names = prnMappings.prnMappings.map(([name]) => name);

  assert.equal(new Set(names).size, names.length);
});

test("the paper and fibre filter returns only the paper/board and fibre PRNs", () => {
  const filtered = mappingNamed(prnMappings.prnMappings, "journey-producer-prns-filter-awaiting-paperfiber.json");

  assert.deepEqual(filtered.Response.BodyAsJson.items.map((prn) => prn.prnNumber).sort(), ["PRN128", "PRN132"]);
});

test("the wood filter is empty because no wood PRN is awaiting", () => {
  const filtered = mappingNamed(prnMappings.prnMappings, "journey-producer-prns-filter-awaiting-wood.json");

  assert.equal(filtered.Response.BodyAsJson.totalItems, 0);
});

test("the tonnage sorts put the largest and smallest PRNs first", () => {
  const descending = mappingNamed(prnMappings.prnMappings, "journey-producer-prns-sort-tonnage-desc.json");
  const ascending = mappingNamed(prnMappings.prnMappings, "journey-producer-prns-sort-tonnage-asc.json");

  assert.equal(descending.Response.BodyAsJson.items[0].prnNumber, "PRN127");
  assert.equal(ascending.Response.BodyAsJson.items[0].prnNumber, "PRN128");
});

const journeyYear = Number(prns.producerPrns[0].obligationYear);

const paramsOf = (mapping) =>
  Object.fromEntries(mapping.Request.Params.map((param) => [param.Name, param.Matchers[0].Pattern]));

const priorityOf = (list, name) => mappingNamed(list, name).Priority;

// The year stubs follow the date, so the tests that describe them pin it: June of the journey year is outside the
// December waste window, and 15 December of the journey year is inside it.
const outsideWindow = new Date(Date.UTC(journeyYear, 5, 15, 12));
const insideWindow = new Date(Date.UTC(journeyYear, 11, 15, 12));
const yearMappingsAt = (now) => ({
  producer: prnMappings.yearMappings({
    prefix: "journey-producer-prns",
    searchMapping: prnMappings.prnSearchMapping,
    items: prnMappings.searchPrns().items,
    filters: prnMappings.prnFilters,
    sorts: prnMappings.prnSorts,
    now,
  }),
  compliance: prnMappings.yearMappings({
    prefix: "journey-compliance-scheme-prns",
    searchMapping: prnMappings.compliancePrnSearchMapping,
    items: prns.complianceAwaitingSearchItems,
    now,
  }),
});

test("a year no note can be accepted into answers with an empty list whatever the filter, sort or page", () => {
  const next = mappingNamed(yearMappingsAt(outsideWindow).producer, `journey-producer-prns-year-${journeyYear + 1}.json`);

  assert.deepEqual(next.Response.BodyAsJson, { items: [], totalItems: 0 });
  assert.deepEqual(paramsOf(next), { acceptableIntoYear: String(journeyYear + 1) });
  assert.ok(next.Priority < priorityOf(prnMappings.prnMappings, "journey-producer-prns-filter-awaiting-all-sort-date-issued-desc.json"));
});

test("the journey year's year-wide mapping lists every note but the expired one, which no year takes", () => {
  const year = mappingNamed(prnMappings.prnMappings, `journey-producer-prns-year-${journeyYear}.json`);
  const numbers = year.Response.BodyAsJson.items.map((prn) => prn.prnNumber);

  assert.equal(year.Response.BodyAsJson.totalItems, 11);
  assert.equal(numbers.includes("PRN882"), false);
});

test("the expired notes are listed without a year but in no year, and each can be opened on its own", () => {
  const singleReads = new Set(
    prnMappings.prnMappings
      .map(([, mapping]) => mapping.Request?.Path?.Matchers?.[0]?.Pattern)
      .filter((path) => typeof path === "string"),
  );

  for (const prn of [...prns.producerExpiredPrns, ...prns.complianceExpiredPrns]) {
    assert.equal(prn.prnStatus, "AWAITINGACCEPTANCE");
    assert.equal(prn.decemberWaste, false);
    assert.ok(singleReads.has(`/api/v1/prn/${prn.externalId}`), `${prn.prnNumber} has no single-PRN mapping`);
    for (const year of [journeyYear, journeyYear + 1]) {
      for (const [name, mapping] of prnMappings.prnMappings.filter(([n]) => n.includes(`-year-${year}`))) {
        assert.equal(
          (mapping.Response?.BodyAsJson?.items ?? []).some((item) => item.prnNumber === prn.prnNumber),
          false,
          `${prn.prnNumber} is in ${name}`,
        );
      }
    }
  }
  assert.equal(prns.complianceExpiredPrns[0].isExport, true);
});

test("the expired notes stay out of the obligation inputs, so the awaiting counts and totals are unchanged", () => {
  const expired = new Set([...prns.producerExpiredPrns, ...prns.complianceExpiredPrns].map((prn) => prn.prnNumber));

  assert.equal(prns.producerPrns.some((prn) => expired.has(prn.prnNumber)), false);
  assert.equal(prns.complianceAwaitingSearchItems.some((prn) => expired.has(prn.prnNumber)), false);
});

test("single-item pages return the nth newest note and the full total", () => {
  const first = mappingNamed(prnMappings.prnMappings, `journey-producer-prns-year-${journeyYear}-size-1-page-1.json`);
  const second = mappingNamed(prnMappings.prnMappings, `journey-producer-prns-year-${journeyYear}-size-1-page-2.json`);

  assert.deepEqual(paramsOf(first), {
    acceptableIntoYear: String(journeyYear),
    filterBy: "awaiting-all",
    pageSize: "1",
    page: "1",
  });
  assert.equal(first.Response.BodyAsJson.totalItems, 11);
  assert.deepEqual(first.Response.BodyAsJson.items.map((prn) => prn.prnNumber), ["PRN123"]);
  assert.equal(second.Response.BodyAsJson.items.length, 1);
  assert.notEqual(second.Response.BodyAsJson.items[0].prnNumber, "PRN123");
});

test("a page past the end has no items but keeps the total, and ranks below the exact pages", () => {
  const past = mappingNamed(prnMappings.prnMappings, `journey-producer-prns-year-${journeyYear}-size-1-past-end.json`);
  const exact = mappingNamed(prnMappings.prnMappings, `journey-producer-prns-year-${journeyYear}-size-1-page-1.json`);

  assert.deepEqual(past.Response.BodyAsJson, { items: [], totalItems: 11 });
  assert.deepEqual(paramsOf(past), {
    acceptableIntoYear: String(journeyYear),
    filterBy: "awaiting-all",
    pageSize: "1",
  });
  assert.ok(exact.Priority < past.Priority);
});

test("inside the December waste window the next year lists the journey year's December waste notes", () => {
  const { producer, compliance } = yearMappingsAt(insideWindow);
  const numbers = (mapping) => mapping.Response.BodyAsJson.items.map((prn) => prn.prnNumber);
  const producerNext = mappingNamed(producer, `journey-producer-prns-year-${journeyYear + 1}.json`);
  const complianceNext = mappingNamed(compliance, `journey-compliance-scheme-prns-year-${journeyYear + 1}.json`);

  assert.deepEqual(numbers(producerNext), ["PRN870"]);
  assert.equal(producerNext.Response.BodyAsJson.totalItems, 1);
  assert.deepEqual(numbers(complianceNext), ["PRN872"]);
  assert.equal(complianceNext.Response.BodyAsJson.totalItems, 1);
});

test("the compliance scheme gets the same year and paging mappings for its own notes", () => {
  const { compliance } = yearMappingsAt(outsideWindow);
  const next = mappingNamed(compliance, `journey-compliance-scheme-prns-year-${journeyYear + 1}.json`);
  const last = mappingNamed(
    compliance,
    `journey-compliance-scheme-prns-year-${journeyYear}-size-1-page-8.json`,
  );

  assert.deepEqual(next.Response.BodyAsJson, { items: [], totalItems: 0 });
  assert.equal(last.Response.BodyAsJson.totalItems, 8);
  assert.equal(last.Response.BodyAsJson.items.length, 1);
  assert.equal(last.Request.Headers[0].Matchers[0].Pattern, "5165d0cb-fb61-4fd4-8b5e-75fa0e99a323");
});

const nextYear = journeyYear + 1;
const nextYearName = (suffix = "") => `journey-producer-prns-year-${nextYear}${suffix}.json`;
const numbersOf = (mapping) => mapping.Response.BodyAsJson.items.map((prn) => prn.prnNumber);
const decemberNote = prns.producerPrns.find((prn) => prn.prnNumber === "PRN870");
const filterNamesFor = (prn) =>
  Object.keys(prnMappings.prnFilters).filter((name) => prnMappings.prnFilters[name](prn));

test("a year combined with a filter keeps the filter, so a next-year request for another material lists nothing", () => {
  const { producer } = yearMappingsAt(insideWindow);
  const matching = filterNamesFor(decemberNote);
  const other = Object.keys(prnMappings.prnFilters).find((name) => !matching.includes(name));

  assert.ok(matching.length > 1, "the December note matches its material filter and awaiting-all");
  assert.ok(other, "a filter for a different material exists");
  for (const name of matching) {
    assert.deepEqual(numbersOf(mappingNamed(producer, nextYearName(`-filter-${name}`))), ["PRN870"]);
  }
  const unrelated = mappingNamed(producer, nextYearName(`-filter-${other}`));

  assert.deepEqual(unrelated.Response.BodyAsJson, { items: [], totalItems: 0 });
  assert.deepEqual(paramsOf(unrelated), { acceptableIntoYear: String(nextYear), filterBy: other });
});

test("a year combined with a sort answers from the acceptable notes and keeps the total", () => {
  const { producer } = yearMappingsAt(insideWindow);
  const sorted = mappingNamed(producer, nextYearName("-sort-tonnage-asc"));

  assert.deepEqual(paramsOf(sorted), { acceptableIntoYear: String(nextYear), sortBy: "tonnage-asc" });
  assert.deepEqual(sorted.Response.BodyAsJson, { items: [decemberNote], totalItems: 1 });
});

test("a year with a filter and a sort is answered too, and each stub outranks the less specific one", () => {
  const { producer } = yearMappingsAt(insideWindow);
  const both = mappingNamed(producer, nextYearName("-filter-awaiting-all-sort-tonnage-desc"));
  const filterOnly = mappingNamed(producer, nextYearName("-filter-awaiting-all"));
  const sortOnly = mappingNamed(producer, nextYearName("-sort-tonnage-desc"));
  const yearWide = mappingNamed(producer, nextYearName());
  const page = mappingNamed(prnMappings.prnMappings, `journey-producer-prns-year-${journeyYear}-size-1-page-1.json`);

  assert.deepEqual(numbersOf(both), ["PRN870"]);
  assert.ok(page.Priority < both.Priority);
  assert.ok(both.Priority < filterOnly.Priority);
  assert.ok(filterOnly.Priority < sortOnly.Priority);
  assert.ok(sortOnly.Priority < yearWide.Priority);
});

test("a year with no acceptable notes needs no filter or sort stubs because the empty year-wide stub answers everything", () => {
  const { producer } = yearMappingsAt(outsideWindow);
  const names = producer.map(([name]) => name).filter((name) => name.includes(`-year-${nextYear}`));

  assert.deepEqual(names, [nextYearName()]);
});

test("a year every note can be accepted into leaves filtering and sorting to the filter and sort mappings", () => {
  const producer = prnMappings.yearMappings({
    prefix: "journey-producer-prns",
    searchMapping: prnMappings.prnSearchMapping,
    items: prns.producerPrns,
    filters: prnMappings.prnFilters,
    sorts: prnMappings.prnSorts,
    now: outsideWindow,
  });
  const names = producer.map(([name]) => name).filter((name) => name.includes(`-year-${journeyYear}-`));

  assert.equal(names.some((name) => name.includes("-filter-") || name.includes("-sort-")), false);
});

test("the compliance scheme has no filter or sort mappings to combine with a year", () => {
  const { compliance } = yearMappingsAt(insideWindow);

  assert.equal(compliance.some(([name]) => name.includes("-filter-") || name.includes("-sort-")), false);
});

test("CSV searches count only notes assigned to the requested year across all statuses", () => {
  for (const account of ["producer", "compliance-scheme"]) {
    const assigned = (year) => mappingNamed(prnMappings.prnMappings, `journey-${account}-prns-assigned-${year}.json`);
    const current = assigned(journeyYear);
    assert.deepEqual(paramsOf(current), { obligationYear: String(journeyYear) });
    const { items, totalItems } = current.Response.BodyAsJson;
    assert.equal(totalItems, items.length);
    assert.ok(items.every((note) => note.obligationYear === String(journeyYear)));
    assert.deepEqual(new Set(items.map((note) => note.prnStatus)), new Set(["AWAITINGACCEPTANCE", "ACCEPTED", "REJECTED", "CANCELLED"]));
    assert.ok(assigned(journeyYear - 1).Response.BodyAsJson.items.some((note) => note.decemberWaste));
    assert.deepEqual(assigned(journeyYear + 1).Response.BodyAsJson, { items: [], totalItems: 0 });
  }
});

test("the export contract includes the assigned year and organisation for each row", () => {
  for (const account of ["producer", "compliance-scheme"]) {
    const entry = mappingNamed(prnMappings.prnMappings, `journey-${account}-prns-export-${journeyYear}.json`);
    const [header, ...rows] = entry.Response.BodyAsJson;
    assert.equal(paramsOf(entry).obligationYear, String(journeyYear));
    assert.deepEqual(header.slice(0, 3), ["organisationId", "obligationYear", "prnNumber"]);
    assert.ok(rows.length > 0);
    for (const row of rows) {
      assert.equal(row.length, header.length);
      assert.equal(row[0], entry.Request.Headers[0].Matchers[0].Pattern);
      assert.equal(row[1], String(journeyYear));
    }
  }
});
