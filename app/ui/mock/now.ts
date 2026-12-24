/** The time of the samples. The pictures of the documentation set it, so that they look the same each time. */
export const now = (): Date => new Date(process.env.MOCK_NOW ?? Date.now());
