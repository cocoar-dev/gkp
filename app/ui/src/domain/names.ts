/** Letters of the longest word. A title is set as large as this word allows, so that no word breaks. */
export const longestWord = (name: string): number => Math.max(1, ...name.split(/[\s\u00ad-]+/).map((word) => [...word].length));

/** The host of a client that names itself with the address of a document, as many assistants do, otherwise the name it has. */
export const clientName = (client: string): string => (URL.canParse(client) && new URL(client).host) || client;

/** The first letters of up to two parts of the name of a person. */
export const initials = (name: string): string => name.split(/[\s.@_-]+/).filter(Boolean).slice(0, 2).map((part) => [...part][0]!.toUpperCase()).join('');
