use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, Copy, PartialEq, Serialize, Deserialize)]
pub struct Position {
    pub lat: f64,
    pub lon: f64,
}

/// Great-circle distance in metres on a mean sphere; within 0.6 % of the ellipsoid, enough to compare places.
pub fn distance(a: Position, b: Position) -> f64 {
    let (lat_a, lat_b) = (a.lat.to_radians(), b.lat.to_radians());
    let half_lat = ((lat_b - lat_a) / 2.0).sin();
    let half_lon = ((b.lon - a.lon).to_radians() / 2.0).sin();
    let h = half_lat * half_lat + lat_a.cos() * lat_b.cos() * half_lon * half_lon;
    2.0 * 6_371_008.8 * h.sqrt().min(1.0).asin()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn measures_a_known_distance() {
        let cathedral = Position { lat: 48.2085, lon: 16.3731 };
        let opera = Position { lat: 48.2033, lon: 16.3696 };
        let metres = distance(cathedral, opera);
        assert!((metres - 634.0).abs() < 5.0, "{metres}");
        assert_eq!(distance(opera, opera), 0.0);
    }

    #[test]
    fn crosses_the_date_line() {
        let metres = distance(Position { lat: 0.0, lon: 179.999 }, Position { lat: 0.0, lon: -179.999 });
        assert!((metres - 222.4).abs() < 1.0, "{metres}");
    }
}
