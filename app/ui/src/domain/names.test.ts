import { expect, it } from 'vitest';
import { longestWord } from './names';

it('finds the word that decides how large a title can be', () => {
  expect(longestWord('Museum am Lindenplatz')).toBe(11);
  expect(longestWord('Neustadt-Nordwind')).toBe(8);
  expect(longestWord('')).toBe(1);
});
