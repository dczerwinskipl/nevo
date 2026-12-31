/** UUIDv7 uses 48 timestamp bits and keeps the random UUID's variant and 74 random bits. */
export function operationId() {
  const time = Date.now().toString(16).padStart(12, '0');
  return `${time.slice(0, 8)}-${time.slice(8)}-7${crypto.randomUUID().slice(15)}`;
}
