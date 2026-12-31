/** The present values that are not what the two fields of a room hold. */
export const differencesOf = (
  fields: { name: string; capacity: number },
  present: { name: string; capacity: number },
) => ({
  name: fields.name.trim() === present.name ? undefined : present.name,
  capacity: fields.capacity === present.capacity ? undefined : present.capacity,
});
