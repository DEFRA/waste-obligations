// WireMock mappings for PRN search, sort, filter and single-PRN reads.

import { acceptableIntoYear } from "./acceptance-year.mjs";
import {
    complianceSchemeId,
    directProducerId,
    obligationYear,
} from "./journey-config.mjs";
import {
    PRN_MATERIAL_ALUMINIUM,
    PRN_MATERIAL_FIBRE,
    PRN_MATERIAL_GLASS_OTHER,
    PRN_MATERIAL_GLASS_REMELT,
    PRN_MATERIAL_PAPER_BOARD,
    PRN_MATERIAL_PLASTIC,
    PRN_MATERIAL_STEEL,
    PRN_MATERIAL_WOOD,
    acceptedCompliancePrn,
    acceptedProducerPrn,
    awaitingCompliancePern,
    complianceAwaitingPrns,
    complianceAwaitingSearchAll,
    complianceDecemberWastePrns,
    complianceExpiredPrns,
    compliancePrn,
    producerAwaitingSearchPrns,
    producerExpiredPrns,
    producerPrns,
    cancelledCompliancePrn,
    cancelledProducerPrn,
    rejectedCompliancePrn,
    rejectedProducerPrn,
} from "./journey-prns.mjs";
import {
    PRN_MAPPING_1,
    PRN_MAPPING_10,
    PRN_MAPPING_2,
    PRN_MAPPING_3,
    exactPath,
    mapping,
    organisationHeader,
    queryParam,
} from "./mapping-helpers.mjs";

// WireMock.Net matches the lowest Priority first, so the most specific
// parameter combination wins and an unrecognised query falls back to every
// PRN in default order.
export const prnSearchMapping = (params, body, priority) => ({
    Priority: priority,
    ...mapping(
        {
            ...exactPath("/api/v1/prn/search"),
            Headers: organisationHeader(directProducerId),
            ...(params.length ? { Params: params } : {}),
        },
        body,
    ),
});

export const byIssueDate = (a, b) => Date.parse(a.issueDate) - Date.parse(b.issueDate);
export const byValue = (key) => (a, b) => {
    if (a[key] < b[key]) {
        return -1;
    }
    if (a[key] > b[key]) {
        return 1;
    }

    return 0;
};
export const descending = (compare) => (a, b) => compare(b, a);
export const prnSorts = {
    "date-issued-desc": descending(byIssueDate),
    "date-issued-asc": byIssueDate,
    "tonnage-desc": descending(byValue("tonnageValue")),
    "tonnage-asc": byValue("tonnageValue"),
    "issued-by-desc": descending(byValue("issuedByOrg")),
    "issued-by-asc": byValue("issuedByOrg"),
    "december-waste-desc": descending(byValue("decemberWaste")),
    "material-desc": descending(byValue("materialName")),
    "material-asc": byValue("materialName"),
};

export const defaultPrnSort = prnSorts["date-issued-desc"];

export const searchPrns = (filter = () => true, sort = defaultPrnSort) => {
    // Break ties on issue date so repeated generation is deterministic.
    const items = producerAwaitingSearchPrns
        .filter(filter)
        .sort((a, b) => sort(a, b) || defaultPrnSort(a, b));

    return { items, totalItems: items.length };
};

export const prnMappings = [
    [
        "journey-producer-prns.json",
        prnSearchMapping([], searchPrns(), PRN_MAPPING_10),
    ],
];

// Mirrors the common backend's filterBy and sortBy handling for awaiting PRNs.
// Without sortBy the backend orders by issue date, newest first.
export const prnFilters = {
    "awaiting-all": () => true,
    "awaiting-aluminium": (prn) => prn.materialName === PRN_MATERIAL_ALUMINIUM,
    "awaiting-glassother": (prn) => prn.materialName === PRN_MATERIAL_GLASS_OTHER,
    "awaiting-glassremelt": (prn) => prn.materialName === PRN_MATERIAL_GLASS_REMELT,
    "awaiting-paperfiber": (prn) =>
        [PRN_MATERIAL_PAPER_BOARD, PRN_MATERIAL_FIBRE].includes(prn.materialName),
    "awaiting-plastic": (prn) => prn.materialName === PRN_MATERIAL_PLASTIC,
    "awaiting-steel": (prn) => prn.materialName === PRN_MATERIAL_STEEL,
    "awaiting-wood": (prn) => prn.materialName === PRN_MATERIAL_WOOD,
};


for (const [sortBy, sort] of Object.entries(prnSorts)) {
    prnMappings.push([
        `journey-producer-prns-sort-${sortBy}.json`,
        prnSearchMapping(
            [queryParam("sortBy", sortBy)],
            searchPrns(undefined, sort),
            PRN_MAPPING_3,
        ),
    ]);
}
for (const [filterBy, filter] of Object.entries(prnFilters)) {
    prnMappings.push([
        `journey-producer-prns-filter-${filterBy}.json`,
        prnSearchMapping(
            [queryParam("filterBy", filterBy)],
            searchPrns(filter),
            PRN_MAPPING_2,
        ),
    ]);
    for (const [sortBy, sort] of Object.entries(prnSorts)) {
        prnMappings.push([
            `journey-producer-prns-filter-${filterBy}-sort-${sortBy}.json`,
            prnSearchMapping(
                [
                    queryParam("filterBy", filterBy),
                    queryParam("sortBy", sortBy),
                ],
                searchPrns(filter, sort),
                PRN_MAPPING_1,
            ),
        ]);
    }
}
// The journey opens a listed PRN, so its single-PRN read returns the same
// record as the search.
export const singlePrnMapping = (prn) =>
    mapping(
        {
            ...exactPath(`/api/v1/prn/${prn.externalId}`),
            Headers: organisationHeader(prn.organisationId),
        },
        prn,
    );

export const acceptedFilter = [queryParam("filterBy", "accepted-all")];
export const rejectedFilter = [queryParam("filterBy", "rejected-all")];
export const cancelledFilter = [queryParam("filterBy", "cancelled-all")];

export const compliancePrnSearchMapping = (params, body, priority) => ({
    Priority: priority,
    ...mapping(
        {
            ...exactPath("/api/v1/prn/search"),
            Headers: organisationHeader(complianceSchemeId),
            ...(params.length ? { Params: params } : {}),
        },
        body,
    ),
});

// Every listed PRN answers a single-PRN read: the bulk accept checks each one
// is still awaiting acceptance before updating it.
prnMappings.push(
    ["journey-producer-prn.json", singlePrnMapping(producerPrns[0])],
    ...producerPrns
        .slice(1)
        .map((prn) => [
            `journey-producer-prn-${prn.prnNumber}.json`,
            singlePrnMapping(prn),
        ]),
    [
        "journey-producer-prns-filter-accepted-all.json",
        prnSearchMapping(
            acceptedFilter,
            { items: [acceptedProducerPrn], totalItems: 1 },
            PRN_MAPPING_2,
        ),
    ],
    [
        "journey-producer-accepted-prn.json",
        singlePrnMapping(acceptedProducerPrn),
    ],
    [
        "journey-producer-prns-filter-rejected-all.json",
        prnSearchMapping(
            rejectedFilter,
            { items: [rejectedProducerPrn], totalItems: 1 },
            PRN_MAPPING_2,
        ),
    ],
    [
        "journey-producer-rejected-prn.json",
        singlePrnMapping(rejectedProducerPrn),
    ],
    [
        "journey-producer-prns-filter-cancelled-all.json",
        prnSearchMapping(
            cancelledFilter,
            { items: [cancelledProducerPrn], totalItems: 1 },
            PRN_MAPPING_2,
        ),
    ],
    [
        "journey-producer-cancelled-prn.json",
        singlePrnMapping(cancelledProducerPrn),
    ],
    [
        "journey-compliance-scheme-prns.json",
        compliancePrnSearchMapping(
            [],
            {
                items: complianceAwaitingSearchAll,
                totalItems: complianceAwaitingSearchAll.length,
            },
            PRN_MAPPING_10,
        ),
    ],
    [
        "journey-compliance-scheme-prns-filter-accepted-all.json",
        compliancePrnSearchMapping(
            acceptedFilter,
            { items: [acceptedCompliancePrn], totalItems: 1 },
            PRN_MAPPING_2,
        ),
    ],
    ["journey-compliance-scheme-prn.json", singlePrnMapping(compliancePrn)],
    [
        "journey-compliance-scheme-awaiting-pern.json",
        singlePrnMapping(awaitingCompliancePern),
    ],
    [
        "journey-compliance-scheme-accepted-prn.json",
        singlePrnMapping(acceptedCompliancePrn),
    ],
    [
        "journey-compliance-scheme-prns-filter-rejected-all.json",
        compliancePrnSearchMapping(
            rejectedFilter,
            { items: [rejectedCompliancePrn], totalItems: 1 },
            PRN_MAPPING_2,
        ),
    ],
    [
        "journey-compliance-scheme-rejected-prn.json",
        singlePrnMapping(rejectedCompliancePrn),
    ],
    [
        "journey-compliance-scheme-prns-filter-cancelled-all.json",
        compliancePrnSearchMapping(
            cancelledFilter,
            { items: [cancelledCompliancePrn], totalItems: 1 },
            PRN_MAPPING_2,
        ),
    ],
    [
        "journey-compliance-scheme-cancelled-prn.json",
        singlePrnMapping(cancelledCompliancePrn),
    ],
);

// Single-PRN reads for the compliance scheme's awaiting PRNs, December waste
// included: a selected PRN is read again before it is accepted, and a December
// waste note is opened to choose the year it counts towards.
for (const prn of [...complianceAwaitingPrns.slice(1), ...complianceDecemberWastePrns]) {
    prnMappings.push([
        `journey-compliance-scheme-prn-${prn.prnNumber}.json`,
        singlePrnMapping(prn),
    ]);
}

// Single-PRN reads for the expired notes: the journey opens each one, and its
// accept and reject steps read it again.
for (const [prefix, prn] of [
    ...producerExpiredPrns.map((note) => ["journey-producer-prn", note]),
    ...complianceExpiredPrns.map((note) => ["journey-compliance-scheme-prn", note]),
]) {
    prnMappings.push([`${prefix}-${prn.prnNumber}.json`, singlePrnMapping(prn)]);
}

// The frontends no longer filter by year or page the list themselves: they pass
// acceptableIntoYear, page and pageSize and show what the backend returns. These
// stubs answer the requests the journeys make, with the backend's behaviour:
//   - a year no note can be accepted into is an empty list, whatever the filter or sort;
//   - one note per page (the obligations count asks for a single note and reads
//     the total), then a page past the end has no notes but keeps the total.
// Other page sizes are served by the mappings above, which return every note, so
// they only suit a year whose notes all fit on the page. Priorities are negative
// so the most specific stub wins over the filter and sort mappings.
// A year combined with a filter or sort must keep the filter and sort, so those
// stubs rank above the year-wide one, and the count's single-note pages rank
// above both.
const YEAR_PAGE_PRIORITY = -6;
const YEAR_PAST_END_PRIORITY = -5;
const YEAR_FILTER_SORT_PRIORITY = -4;
const YEAR_FILTER_PRIORITY = -3;
const YEAR_SORT_PRIORITY = -2;
const YEAR_WIDE_PRIORITY = -1;

const sortedBy = (items, sort = defaultPrnSort) =>
    [...items].sort((a, b) => sort(a, b) || defaultPrnSort(a, b));

// The year-wide stub above would otherwise answer a year combined with a filter
// or sort and ignore them, so each combination is answered from the notes
// acceptable into the year, filtered and sorted the way the backend does.
const yearFilterAndSortMappings = ({
    prefix,
    searchMapping,
    acceptable,
    year,
    yearParam,
    filters,
    sorts,
}) => {
    const matchAll = () => true;
    const answer = (filter, sort) => {
        const matching = sortedBy(acceptable.filter(filter), sort);

        return { items: matching, totalItems: matching.length };
    };
    const mappings = [];

    for (const [sortBy, sort] of Object.entries(sorts)) {
        mappings.push([
            `${prefix}-year-${year}-sort-${sortBy}.json`,
            searchMapping(
                [yearParam, queryParam("sortBy", sortBy)],
                answer(matchAll, sort),
                YEAR_SORT_PRIORITY,
            ),
        ]);
    }
    for (const [filterBy, filter] of Object.entries(filters)) {
        mappings.push([
            `${prefix}-year-${year}-filter-${filterBy}.json`,
            searchMapping(
                [yearParam, queryParam("filterBy", filterBy)],
                answer(filter, defaultPrnSort),
                YEAR_FILTER_PRIORITY,
            ),
        ]);
        for (const [sortBy, sort] of Object.entries(sorts)) {
            mappings.push([
                `${prefix}-year-${year}-filter-${filterBy}-sort-${sortBy}.json`,
                searchMapping(
                    [
                        yearParam,
                        queryParam("filterBy", filterBy),
                        queryParam("sortBy", sortBy),
                    ],
                    answer(filter, sort),
                    YEAR_FILTER_SORT_PRIORITY,
                ),
            ]);
        }
    }

    return mappings;
};

export const yearMappings = ({
    prefix,
    searchMapping,
    items,
    filters = {},
    sorts = {},
    now = new Date(),
}) => {
    const journeyYear = Number(obligationYear);
    const mappings = [];

    for (const year of [journeyYear, journeyYear + 1]) {
        const acceptable = items.filter((prn) => acceptableIntoYear(prn, year, now));
        const yearParam = queryParam("acceptableIntoYear", String(year));

        if (acceptable.length < items.length) {
            mappings.push([
                `${prefix}-year-${year}.json`,
                searchMapping(
                    [yearParam],
                    { items: acceptable, totalItems: acceptable.length },
                    YEAR_WIDE_PRIORITY,
                ),
            ]);
        }
        if (acceptable.length === 0) {
            continue;
        }

        if (acceptable.length < items.length) {
            mappings.push(
                ...yearFilterAndSortMappings({
                    prefix,
                    searchMapping,
                    acceptable,
                    year,
                    yearParam,
                    filters,
                    sorts,
                }),
            );
        }

        const sizeOne = [
            yearParam,
            queryParam("filterBy", "awaiting-all"),
            queryParam("pageSize", "1"),
        ];
        acceptable.forEach((prn, index) => {
            mappings.push([
                `${prefix}-year-${year}-size-1-page-${index + 1}.json`,
                searchMapping(
                    [...sizeOne, queryParam("page", String(index + 1))],
                    { items: [prn], totalItems: acceptable.length },
                    YEAR_PAGE_PRIORITY,
                ),
            ]);
        });
        mappings.push([
            `${prefix}-year-${year}-size-1-past-end.json`,
            searchMapping(
                sizeOne,
                { items: [], totalItems: acceptable.length },
                YEAR_PAST_END_PRIORITY,
            ),
        ]);
    }

    return mappings;
};

prnMappings.push(
    ...yearMappings({
        prefix: "journey-producer-prns",
        searchMapping: prnSearchMapping,
        items: searchPrns().items,
        filters: prnFilters,
        sorts: prnSorts,
    }),
    ...yearMappings({
        prefix: "journey-compliance-scheme-prns",
        searchMapping: compliancePrnSearchMapping,
        items: complianceAwaitingSearchAll,
    }),
);

// CSV downloads include every status and use the assigned year, even for
// December waste. The provider's export is a header followed by ordered value arrays.
const complianceRecordYear = 2025;
const exportFields = ["organisationId", "obligationYear", "prnNumber", "isExport", "prnStatus", "issuedByOrg", "organisationName", "accreditationNumber", "issueDate", "decemberWaste", "materialName", "processToBeUsed", "tonnageValue", "statusUpdatedOn", "lastUpdatedDate", "issuerNotes"];
for (const [account, searchMapping, notes] of [
    ["producer", prnSearchMapping, [...producerAwaitingSearchPrns, acceptedProducerPrn, rejectedProducerPrn, cancelledProducerPrn]],
    ["compliance-scheme", compliancePrnSearchMapping, [...complianceAwaitingSearchAll, acceptedCompliancePrn, rejectedCompliancePrn, cancelledCompliancePrn]],
]) {
    const current = Number(obligationYear);
    for (const year of new Set([complianceRecordYear, current - 1, current, current + 1])) {
        const items = notes.filter((note) => note.obligationYear === String(year)).sort(defaultPrnSort);
        prnMappings.push(
      [
              `journey-${account}-prns-assigned-${year}.json`,
              searchMapping([queryParam("obligationYear", String(year))], { items, totalItems: items.length }, YEAR_WIDE_PRIORITY),
      ],
      [
              `journey-${account}-prns-export-${year}.json`,
              mapping({
                  ...exactPath("/api/v1/prn/export"),
                  Headers: organisationHeader(account === "producer" ? directProducerId : complianceSchemeId),
                  // WireMock.Net splits comma-separated query values. The adapter validates
                  // the exact ordered header against its request before consuming any row.
                  Params: [queryParam("obligationYear", String(year))],
              }, [exportFields, ...items.map((note) => exportFields.map((field) => note[field] ?? null))]),
      ],
    );
  }
}
