import { CoarIconMapSource } from '@cocoar/vue-ui';

/** Line icons of Lucide (ISC): the signs of the categories, and what the components do not have themselves. */
const files = import.meta.glob<string>(
  '/node_modules/lucide-static/icons/{activity,badge-info,banknote,bed,beer,bot,book-open,briefcase-business,bus,calendar-clock,castle,church,circle-parking,clapperboard,coffee,combine,compass,cross,drama,ferris-wheel,fingerprint-pattern,flag,flower,fuel,graduation-cap,heart-pulse,history,hospital,landmark,locate-fixed,luggage,map,map-pin,map-pinned,mail,martini,moon-star,mountain,music,navigation,palette,paw-print,phone,pill,plane,plug,sandwich,shapes,shopping-bag,shopping-basket,shopping-cart,sliders-horizontal,sparkles,split,stethoscope,tent,ticket,tower-control,train-front,trees,trophy,umbrella,unplug,utensils,washing-machine,waves,waves-ladder,dumbbell}.svg',
  { eager: true, query: '?raw', import: 'default' },
);

const svgs = Object.fromEntries(
  Object.entries(files).map(([path, svg]) => [path.slice(path.lastIndexOf('/') + 1, -'.svg'.length), svg.slice(svg.indexOf('<svg')).replace('stroke-width="2"', 'stroke-width="1.75"')]),
);

export const iconSource = new CoarIconMapSource(svgs);

/** The sign of each category of the reference. A new category gets the pin until it has its own. */
const signs: Record<string, string> = {
  attraction: 'ferris-wheel', museum: 'landmark', gallery: 'palette', monument: 'tower-control', historic_site: 'castle', place_of_worship: 'church', square: 'map-pinned', cemetery: 'flower',
  park: 'trees', playground: 'shapes', natural_feature: 'mountain', beach: 'umbrella',
  zoo: 'paw-print', amusement_park: 'ferris-wheel', theatre: 'drama', music_venue: 'music', cinema: 'clapperboard', nightlife: 'moon-star', stadium: 'trophy', event_venue: 'ticket',
  restaurant: 'utensils', cafe: 'coffee', pub: 'beer', bar: 'martini', fast_food: 'sandwich',
  hotel: 'bed', lodging: 'bed', campground: 'tent',
  shopping_mall: 'shopping-bag', market: 'shopping-basket', supermarket: 'shopping-cart', store: 'shopping-bag',
  airport: 'plane', station: 'train-front', parking: 'circle-parking', fuel: 'fuel', transport: 'bus',
  swimming: 'waves-ladder', sport: 'dumbbell', wellness: 'waves',
  pharmacy: 'pill', hospital: 'hospital', bank: 'banknote', public_service: 'landmark', library: 'book-open', laundry: 'washing-machine', travel_service: 'luggage',
  district: 'map', health: 'stethoscope', education: 'graduation-cap', business: 'briefcase-business',
};
const groupSigns: Record<string, string> = {
  sight: 'landmark', nature: 'trees', entertainment: 'drama', food: 'utensils', lodging: 'bed', shopping: 'shopping-bag', transport: 'train-front', sport: 'dumbbell', service: 'badge-info', area: 'map', other: 'map-pin',
};

export const categorySign = (category: string): string => signs[category] ?? 'map-pin';
export const groupSign = (group: string): string => groupSigns[group] ?? 'map-pin';

/** The drawing of a sign, for what is no component, such as the map. */
export const signSvg = (sign: string): string => svgs[sign] ?? svgs['map-pin']!;
