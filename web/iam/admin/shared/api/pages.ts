import { http } from './http';

/** The most the API gives at once. */
const PAGE = 500;

/** A whole list, page by page: a part of it would look complete on the screen. */
export async function readAll<Item>(url: string): Promise<Item[]> {
  const items: Item[] = [];
  for (;;) {
    const page = await http.get<Item[]>(url, { params: { skip: items.length, take: PAGE } });
    items.push(...page);
    if (page.length < PAGE) {
      return items;
    }
  }
}
