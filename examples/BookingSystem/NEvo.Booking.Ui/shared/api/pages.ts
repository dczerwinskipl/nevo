import { http } from './http';

/** The most the services give at once. */
const PAGE = 100;

/** A whole list that the API gives in pages; `url` may have a query of its own. */
export async function readAll<Item>(url: string): Promise<Item[]> {
  const items: Item[] = [];
  const query = url.includes('?') ? '&' : '?';
  for (;;) {
    const page = await http.get<{ items: Item[]; total: number }>(`${url}${query}skip=${items.length}&take=${PAGE}`);
    items.push(...page.items);
    // An empty page: items were deleted while the pages were read.
    if (items.length >= page.total || page.items.length === 0) {
      return items;
    }
  }
}
