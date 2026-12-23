import { expect, it } from 'vitest';
import { initials, longestWord } from './names';

it('finds the word that decides how large a title can be', () => {
  expect(longestWord('Museum am Lindenplatz')).toBe(11);
  expect(longestWord('Neustadt-Nordwind')).toBe(8);
  expect(longestWord('')).toBe(1);
});

it('shows a person with the first letters of the name', () => {
  expect(initials('Alex Example')).toBe('AE');
  expect(initials('kim.beispiel@example.org')).toBe('KB');
  expect(initials('Sam von der Probe')).toBe('SV');
  expect(initials('')).toBe('');
});
