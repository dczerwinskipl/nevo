/** One address on each line. */
export const linesOf = (text: string) =>
  text
    .split('\n')
    .map((line) => line.trim())
    .filter(Boolean);

export const areAddresses = (addresses: string[]) => addresses.every((address) => URL.canParse(address));
