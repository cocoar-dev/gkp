<script setup lang="ts">
/** A picture of a sea chart: an invented coast with its light, and a course that leads there. */
const COAST = 'M1100 90C960 130 900 70 826 116c-52 32-30 88-86 112-46 20-98-4-138 38-38 40 8 82-10 118-12 26 44 28 72 54 40 36 28 86 74 112 52 28 44 82 92 112 44 28 62 82 52 134-12 62 50 92 218 124Z';
const ISLAND = 'M196 206c34-26 86-22 104 8 14 24-10 40-8 64 2 30-46 42-74 22-34-24-56-66-22-94Z';
const ROCK = 'M418 742c14-12 40-8 44 8 4 18-20 30-38 22-14-6-18-20-6-30Z';
const HILLS = ['M1100 250c-90 0-150-40-206 10-50 46-20 96 30 130 60 40 110 30 176 60Z', 'M1100 300c-60 0-106-16-140 14-32 28-10 62 24 82 40 24 76 18 116 34Z'];
/** Wide lines along the coast, one over the other, are the depths. Around a rock they are circles. */
const SHORES = [COAST, ISLAND, 'M407 755a24 24 0 1 0 48 0a24 24 0 1 0-48 0Z'];
const DEPTHS = [260, 170, 90, 34];
const SOUNDINGS: [x: number, y: number, metres: number][] = [
  [92, 118, 41], [388, 128, 36], [560, 104, 28], [470, 236, 19], [112, 352, 38], [348, 372, 27], [468, 470, 14], [92, 560, 44],
  [286, 640, 31], [540, 566, 17], [640, 650, 12], [560, 800, 23], [730, 800, 9], [330, 880, 35], [130, 800, 47], [620, 930, 26], [840, 940, 11],
];
</script>

<template>
  <svg viewBox="0 0 1000 1000" preserveAspectRatio="xMidYMid slice" aria-hidden="true">
    <rect class="water" x="-1000" y="-1000" width="3000" height="3000" />
    <g v-for="(width, index) in DEPTHS" :key="width" class="depth" :style="{ '--near': `${(index + 1) * 11}%` }" :stroke-width="width">
      <path v-for="shore in SHORES" :key="shore" :d="shore" />
    </g>
    <path class="grid" d="M0 180H1000M0 500H1000M0 820H1000M180 0V1000M500 0V1000M820 0V1000" />
    <path v-for="land in [COAST, ISLAND, ROCK]" :key="land" class="land" :d="land" />
    <path v-for="hill in HILLS" :key="hill" class="hill" :d="hill" />
    <text v-for="[x, y, metres] in SOUNDINGS" :key="`${x} ${y}`" class="sounding" :x="x" :y="y">{{ metres }}</text>
    <path class="course" d="M-40 834 246 548 566 402" />
    <circle class="turn" cx="246" cy="548" r="7" />
    <g transform="translate(606 384)">
      <path class="flare" d="M8-10C10-46 36-88 72-91c16-1 22 13 16 28C75-33 38-15 8-10Z" />
      <circle class="light" r="11" />
      <!-- As charts write it: one flash every six seconds. -->
      <text class="character" x="26" y="30">Fl 6s 24m</text>
    </g>
  </svg>
</template>

<style scoped>
svg {
  display: block;
  width: 100%;
  height: 100%;
}

.water {
  fill: var(--chart-water);
}

.depth {
  fill: none;
  stroke: color-mix(in oklab, var(--chart-shore) var(--near), var(--chart-water));
  stroke-linejoin: round;
}

.grid {
  fill: none;
  stroke: var(--chart-shore);
  stroke-width: 1;
  opacity: 0.45;
}

.land {
  fill: var(--chart-land);
  stroke: var(--chart-shore);
  stroke-width: 2;
}

.hill {
  fill: var(--chart-block);
}

text {
  font: 500 17px var(--coar-font-family-body);
}

.sounding {
  fill: var(--chart-water-text);
  text-anchor: middle;
}

.course {
  fill: none;
  stroke: var(--chart-ink);
  stroke-width: 2.5;
  stroke-dasharray: 16 9;
}

.turn {
  fill: var(--chart-water);
  stroke: var(--chart-ink);
  stroke-width: 2.5;
}

.light {
  fill: var(--chart-ink);
}

.flare {
  fill: var(--chart-flare);
  animation: flash 6s infinite;
}

.character {
  fill: var(--chart-text);
  font-style: italic;
}

@keyframes flash {
  0%,
  22%,
  100% {
    opacity: 1;
  }

  50%,
  80% {
    opacity: 0.35;
  }
}

@media (prefers-reduced-motion: reduce) {
  .flare {
    animation: none;
  }
}
</style>
