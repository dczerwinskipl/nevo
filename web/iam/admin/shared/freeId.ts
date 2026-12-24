/** "Obsługa klienta" is `obsluga-klienta`. */
const slug = (text: string) =>
  text
    .toLowerCase()
    .replace(/ł/g, 'l')
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-|-$/g, '');

/** An id made of a name, with a number when another one has it. */
export function freeId(name: string, taken: string[] = []) {
  const base = slug(name);
  let id = base;
  for (let next = 2; taken.includes(id); next++) {
    id = `${base}-${next}`;
  }

  return id;
}
