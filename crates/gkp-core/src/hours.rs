//! Opening hours of single days, and whether a place is open at a moment, in local time. What nobody knows is `unknown`, never `closed`.
use serde::{Deserialize, Serialize};

/// One evaluation covers a journey, not an open-ended future.
pub const MAX_DAYS: i64 = 400;
const MAX_RULES: usize = 100;
/// How many days after a moment the end of its state is looked for. The calendar of a [`MomentRequest`] covers them.
const DAYS_AHEAD: i32 = 7;
/// Minutes of a day.
const DAY: i32 = 1440;

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Request {
    pub schedule: Schedule,
    pub from: String,
    pub until: String,
    /// The days of the period on which the hours of a normal week say little. `null` when the host does not know them.
    #[serde(default)]
    pub calendar: Option<Calendar>,
    /// Whether the place is in business. A closed one has no hours, whatever its schedule says.
    #[serde(default)]
    pub operating_status: Option<OperatingStatus>,
}

/// Asks whether a place is open at a moment.
#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct MomentRequest {
    pub schedule: Schedule,
    /// Local date and time such as `2026-12-26T18:00`.
    pub at: String,
    /// As in [`Request`], from the day before the moment until 7 days after it.
    #[serde(default)]
    pub calendar: Option<Calendar>,
    #[serde(default)]
    pub operating_status: Option<OperatingStatus>,
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Calendar {
    pub holidays: Vec<String>,
    /// No holidays, but many places have other hours: Christmas Eve.
    pub special_days: Vec<String>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum OperatingStatus {
    Operational,
    TemporarilyClosed,
    PermanentlyClosed,
}

#[derive(Debug, Clone, Default, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct Schedule {
    #[serde(default)]
    pub weekly: Vec<Weekly>,
    #[serde(default)]
    pub exceptions: Vec<Exception>,
    #[serde(default)]
    pub public_holidays: Option<HolidayRule>,
    /// First and last day the schedule was published for.
    #[serde(default)]
    pub valid_from: Option<String>,
    #[serde(default)]
    pub valid_until: Option<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Weekly {
    pub days: Vec<Weekday>,
    /// None means closed on these days.
    pub intervals: Vec<Interval>,
    /// A rule with a season goes before one without.
    #[serde(default)]
    pub season: Option<Season>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "lowercase")]
pub enum Weekday {
    Mo,
    Tu,
    We,
    Th,
    Fr,
    Sa,
    Su,
}

/// First and last day as `MM-DD`. May pass the turn of the year.
#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Season {
    pub from: String,
    pub until: String,
}

#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct Interval {
    pub from: String,
    /// Not after `from` means the next day. `24:00` is midnight at the end of the day.
    pub until: String,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub last_admission: Option<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Exception {
    pub from: String,
    pub until: String,
    pub intervals: Vec<Interval>,
    #[serde(default)]
    pub note: Option<String>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "lowercase")]
pub enum HolidayRule {
    Regular,
    Closed,
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Response {
    /// False when the host could not say which days are public holidays.
    pub holidays_known: bool,
    pub days: Vec<Day>,
}

#[derive(Debug, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Opening {
    pub status: Status,
    /// When an open place closes or a closed one opens. `None` when nobody can say, or not within the next days.
    #[serde(skip_serializing_if = "Option::is_none")]
    pub changes_at: Option<String>,
}

#[derive(Debug, PartialEq, Serialize)]
pub struct Day {
    pub date: String,
    pub status: Status,
    pub reason: Reason,
    pub intervals: Vec<DayInterval>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub note: Option<String>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
#[serde(rename_all = "lowercase")]
pub enum Status {
    Open,
    Closed,
    Unknown,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum Reason {
    Exception,
    Holiday,
    SpecialDay,
    Weekly,
    NotCovered,
    OutsideValidity,
    TemporarilyClosed,
    PermanentlyClosed,
}

#[derive(Debug, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct DayInterval {
    #[serde(flatten)]
    pub interval: Interval,
    pub until_next_day: bool,
    /// Only true when a last admission is known and lies after midnight.
    pub last_admission_next_day: bool,
}

pub fn evaluate(request: &Request) -> Result<Response, String> {
    let (from, until) = (parse_date(&request.from)?, parse_date(&request.until)?);
    if until < from || until - from >= MAX_DAYS {
        return Err(format!("the period must have 1 to {MAX_DAYS} days"));
    }
    let hours = Hours::new(&request.schedule, request.calendar.as_ref(), request.operating_status)?;
    Ok(Response { holidays_known: request.calendar.is_some(), days: (from..=until).map(|day| hours.day(day)).collect() })
}

/// The state of a place at a moment and when it ends.
pub fn opening(request: &MomentRequest) -> Result<Opening, String> {
    let invalid = || format!("'{}' is no moment such as 2026-12-26T18:00", request.at);
    let (date, time) = request.at.split_once('T').ok_or_else(invalid)?;
    let (today, now) = (parse_date(date)?, minutes(time)?);
    if now == DAY {
        return Err(invalid());
    }
    let hours = Hours::new(&request.schedule, request.calendar.as_ref(), request.operating_status)?;

    // Both in minutes since the start of today. A night that started yesterday may still last.
    let (mut open, mut unknown) = (Vec::<(i32, i32)>::new(), Vec::new());
    for offset in -1..=DAYS_AHEAD {
        let start = offset * DAY;
        let day = hours.day(today + i64::from(offset));
        if day.status == Status::Unknown {
            unknown.push((start, start + DAY + hours.schedule.longest_night()));
        }
        for DayInterval { interval, .. } in &day.intervals {
            let (from, until) = span(interval);
            match open.last_mut() {
                Some(last) if last.1 >= start + from => last.1 = last.1.max(start + until),
                _ => open.push((start + from, start + until)),
            }
        }
    }
    let is_unknown = |minute: i32| unknown.iter().any(|(from, until)| (*from..*until).contains(&minute));
    let moment = |minute: i32| {
        let time = minute.rem_euclid(DAY);
        format!("{}T{:02}:{:02}", iso(today + i64::from(minute.div_euclid(DAY))), time / 60, time % 60)
    };

    if let Some(&(_, end)) = open.iter().find(|(from, until)| (*from..*until).contains(&now)) {
        // On a day without known hours it stays open when it can be open that early at all.
        let may_go_on = is_unknown(end) && hours.schedule.can_start_by(end.rem_euclid(DAY));
        let ends = end < (DAYS_AHEAD + 1) * DAY && !may_go_on;
        return Ok(Opening { status: Status::Open, changes_at: ends.then(|| moment(end)) });
    }
    if is_unknown(now) {
        return Ok(Opening { status: Status::Unknown, changes_at: None });
    }
    let next = open.iter().map(|(from, _)| *from).find(|from| *from > now);
    let next = next.filter(|next| !unknown.iter().any(|(from, _)| (now..*next).contains(from)));
    Ok(Opening { status: Status::Closed, changes_at: next.map(moment) })
}

/// What decides about the hours of any day.
struct Hours<'a> {
    schedule: Checked<'a>,
    holidays: Vec<i64>,
    special_days: Vec<i64>,
    /// The same for every day of a place that is not in business.
    without_hours: Option<(Status, Reason)>,
}

impl<'a> Hours<'a> {
    fn new(
        schedule: &'a Schedule,
        calendar: Option<&Calendar>,
        operating_status: Option<OperatingStatus>,
    ) -> Result<Self, String> {
        let dates = |days: Option<&Vec<String>>| days.into_iter().flatten().map(|d| parse_date(d)).collect::<Result<Vec<_>, _>>();
        Ok(Self {
            schedule: Checked::new(schedule)?,
            holidays: dates(calendar.map(|c| &c.holidays))?,
            special_days: dates(calendar.map(|c| &c.special_days))?,
            without_hours: match operating_status {
                Some(OperatingStatus::PermanentlyClosed) => Some((Status::Closed, Reason::PermanentlyClosed)),
                // Nobody knows on which day it opens again.
                Some(OperatingStatus::TemporarilyClosed) => Some((Status::Unknown, Reason::TemporarilyClosed)),
                Some(OperatingStatus::Operational) | None => None,
            },
        })
    }

    fn day(&self, day: i64) -> Day {
        match self.without_hours {
            Some((status, reason)) => Day { date: iso(day), status, reason, intervals: vec![], note: None },
            None => self.schedule.day(day, &self.holidays, &self.special_days),
        }
    }
}

impl Schedule {
    fn lists(&self) -> impl Iterator<Item = &Vec<Interval>> {
        self.weekly.iter().map(|w| &w.intervals).chain(self.exceptions.iter().map(|e| &e.intervals))
    }
}

/// A schedule whose dates and times are all readable.
struct Checked<'a> {
    schedule: &'a Schedule,
    seasons: Vec<Option<(u32, u32)>>,
    exceptions: Vec<(i64, i64)>,
    valid: (i64, i64),
}

impl<'a> Checked<'a> {
    fn new(schedule: &'a Schedule) -> Result<Self, String> {
        if schedule.weekly.len() + schedule.exceptions.len() > MAX_RULES {
            return Err(format!("a schedule has at most {MAX_RULES} rules"));
        }
        for list in schedule.lists() {
            check_intervals(list)?;
        }
        if schedule.weekly.iter().any(|w| w.days.is_empty()) {
            return Err("a weekly rule needs at least one day".into());
        }
        let period = |from: &str, until: &str| -> Result<(i64, i64), String> {
            let period = (parse_date(from)?, parse_date(until)?);
            if period.1 < period.0 { Err(format!("{until} is before {from}")) } else { Ok(period) }
        };
        let seasons = schedule
            .weekly
            .iter()
            .map(|w| w.season.as_ref().map(|s| Ok::<_, String>((month_day(&s.from)?, month_day(&s.until)?))).transpose())
            .collect::<Result<_, _>>()?;
        let exceptions = schedule.exceptions.iter().map(|e| period(&e.from, &e.until)).collect::<Result<_, _>>()?;
        let valid = (
            schedule.valid_from.as_deref().map_or(Ok(i64::MIN), parse_date)?,
            schedule.valid_until.as_deref().map_or(Ok(i64::MAX), parse_date)?,
        );
        Ok(Self { schedule, seasons, exceptions, valid })
    }

    /// How far into the next day any of its nights lasts, in minutes. So far a day without known hours leaves the next one unknown.
    fn longest_night(&self) -> i32 {
        self.schedule.lists().flatten().map(|i| span(i).1 - DAY).fold(0, i32::max)
    }

    /// Whether any of its days starts not later than this minute.
    fn can_start_by(&self, minute: i32) -> bool {
        self.schedule.lists().flatten().any(|i| span(i).0 <= minute)
    }

    fn day(&self, day: i64, holidays: &[i64], special_days: &[i64]) -> Day {
        let (_, month, dom) = civil(day);
        let answer = |status, reason, intervals: &[Interval], note: Option<String>| Day {
            date: iso(day),
            status,
            reason,
            intervals: intervals.iter().map(on_day).collect(),
            note,
        };
        let known = |reason, intervals: &[Interval], note| {
            answer(if intervals.is_empty() { Status::Closed } else { Status::Open }, reason, intervals, note)
        };
        // The later exception wins: it was added to refine the earlier one.
        if let Some(i) = self.exceptions.iter().rposition(|(from, until)| (*from..=*until).contains(&day)) {
            let exception = &self.schedule.exceptions[i];
            return known(Reason::Exception, &exception.intervals, exception.note.clone());
        }
        if !(self.valid.0..=self.valid.1).contains(&day) {
            return answer(Status::Unknown, Reason::OutsideValidity, &[], None);
        }
        let applies = |season: &Option<(u32, u32)>| {
            let today = month * 100 + dom;
            season.map(
                |(from, until)| if from <= until { (from..=until).contains(&today) } else { today >= from || today <= until },
            )
        };
        let weekday = weekday(day);
        let rule = |wanted: Option<bool>| {
            let matching = |(w, s): &(&'a Weekly, &Option<(u32, u32)>)| w.days.contains(&weekday) && applies(s) == wanted;
            self.schedule.weekly.iter().zip(&self.seasons).rfind(matching)
        };
        let weekly = rule(Some(true)).or_else(|| rule(None));
        if !weekly.is_some_and(|(_, season)| season.is_some_and(names_its_days)) {
            match self.schedule.public_holidays {
                Some(HolidayRule::Regular) => {}
                Some(HolidayRule::Closed) if holidays.contains(&day) => return known(Reason::Holiday, &[], None),
                _ if holidays.contains(&day) => return answer(Status::Unknown, Reason::Holiday, &[], None),
                _ if special_days.contains(&day) => return answer(Status::Unknown, Reason::SpecialDay, &[], None),
                _ => {}
            }
        }
        match weekly {
            Some((weekly, _)) => known(Reason::Weekly, &weekly.intervals, None),
            None => answer(Status::Unknown, Reason::NotCovered, &[], None),
        }
    }
}

/// `Dec 24-26 off` speaks of these very days, whatever holidays they are. `May-Oct` does not.
fn names_its_days((from, until): (u32, u32)) -> bool {
    let day = |year, date: u32| days_from_civil(year, i64::from(date / 100), i64::from(date % 100));
    day(if until < from { 2025 } else { 2024 }, until) - day(2024, from) < 21
}

fn on_day(interval: &Interval) -> DayInterval {
    let (from, until) = (checked_minutes(&interval.from), checked_minutes(&interval.until));
    let next_day = until <= from;
    let admission = interval.last_admission.as_deref().map(checked_minutes);
    DayInterval {
        interval: interval.clone(),
        until_next_day: next_day,
        last_admission_next_day: next_day && admission.is_some_and(|a| a < from),
    }
}

/// Start and end of a checked interval in minutes since the start of its day.
fn span(interval: &Interval) -> (i32, i32) {
    let (from, until) = (checked_minutes(&interval.from), checked_minutes(&interval.until));
    (from, if until <= from { until + DAY } else { until })
}

/// The minutes of a time that [`check_intervals`] found readable.
fn checked_minutes(time: &str) -> i32 {
    minutes(time).unwrap_or_default()
}

fn check_intervals(intervals: &[Interval]) -> Result<(), String> {
    let mut end = -1;
    for interval in intervals {
        let (from, mut until) = (minutes(&interval.from)?, minutes(&interval.until)?);
        if from == DAY {
            return Err("an interval starts before 24:00".into());
        }
        if until <= from {
            until += DAY;
        }
        if from < end {
            return Err(format!("the interval from {} overlaps the one before", interval.from));
        }
        if let Some(admission) = &interval.last_admission {
            let mut admission = minutes(admission)?;
            if admission < from {
                admission += DAY;
            }
            if admission > until {
                return Err(format!("the last admission is outside {}-{}", interval.from, interval.until));
            }
        }
        end = until;
    }
    Ok(())
}

fn minutes(time: &str) -> Result<i32, String> {
    let invalid = || format!("'{time}' is no time such as 09:30");
    let (h, m) = time.split_once(':').filter(|(h, m)| h.len() == 2 && m.len() == 2).ok_or_else(invalid)?;
    let (h, m) = (digits(h).ok_or_else(invalid)? as i32, digits(m).ok_or_else(invalid)? as i32);
    if m < 60 && h * 60 + m <= DAY { Ok(h * 60 + m) } else { Err(invalid()) }
}

fn month_day(text: &str) -> Result<u32, String> {
    let invalid = || format!("'{text}' is no day such as 04-30");
    // Checked in a leap year, so that a season may end on 29 February.
    parse_date(&format!("2024-{text}")).map_err(|_| invalid())?;
    let (month, day) = text.split_once('-').ok_or_else(invalid)?;
    Ok(digits(month).ok_or_else(invalid)? * 100 + digits(day).ok_or_else(invalid)?)
}

fn digits(text: &str) -> Option<u32> {
    text.bytes().all(|b| b.is_ascii_digit()).then(|| text.parse().ok()).flatten()
}

/// Days since 1970-01-01.
fn parse_date(text: &str) -> Result<i64, String> {
    let invalid = || format!("'{text}' is no date such as 2026-12-24");
    let parts: Vec<&str> = text.split('-').collect();
    let [y, m, d] = parts[..] else { return Err(invalid()) };
    if (y.len(), m.len(), d.len()) != (4, 2, 2) {
        return Err(invalid());
    }
    let part = |text| digits(text).map(i64::from).ok_or_else(invalid);
    let (year, month, day) = (part(y)?, part(m)?, part(d)?);
    if !(1..=12).contains(&month) || day < 1 {
        return Err(invalid());
    }
    let days = days_from_civil(year, month, day);
    // 30 February would come back as another date.
    if civil(days) == (year, month as u32, day as u32) { Ok(days) } else { Err(invalid()) }
}

/// Howard Hinnant's days_from_civil for the Gregorian calendar.
fn days_from_civil(year: i64, month: i64, day: i64) -> i64 {
    let y = if month <= 2 { year - 1 } else { year };
    let era = y.div_euclid(400);
    let day_of_year = (153 * ((month + 9) % 12) + 2) / 5 + day - 1;
    let year_of_era = y.rem_euclid(400);
    era * 146_097 + year_of_era * 365 + year_of_era / 4 - year_of_era / 100 + day_of_year - 719_468
}

fn iso(day: i64) -> String {
    let (year, month, dom) = civil(day);
    format!("{year:04}-{month:02}-{dom:02}")
}

fn civil(days: i64) -> (i64, u32, u32) {
    let z = days + 719_468;
    let era = z.div_euclid(146_097);
    let doe = z.rem_euclid(146_097);
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let month = if mp < 10 { mp + 3 } else { mp - 9 };
    let year = yoe + era * 400 + i64::from(month <= 2);
    (year, month as u32, (doy - (153 * mp + 2) / 5 + 1) as u32)
}

fn weekday(days: i64) -> Weekday {
    use Weekday::*;
    [Th, Fr, Sa, Su, Mo, Tu, We][days.rem_euclid(7) as usize] // 1970-01-01 was a Thursday
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::{Value, json};

    const ALL: [&str; 7] = ["mo", "tu", "we", "th", "fr", "sa", "su"];

    fn evaluate_json(schedule: Value, from: &str, until: &str, holidays: Value) -> Result<Response, String> {
        let calendar = holidays.is_array().then(|| json!({ "holidays": holidays, "specialDays": ["2026-12-24", "2026-12-31"] }));
        let request = json!({ "schedule": schedule, "from": from, "until": until, "calendar": calendar });
        evaluate(&serde_json::from_value(request).map_err(|e| e.to_string())?)
    }

    fn museum() -> Value {
        json!({
            "weekly": [
                { "days": ["tu", "we", "th", "fr", "sa", "su"], "intervals": [{ "from": "10:00", "until": "18:00", "lastAdmission": "17:15" }] },
                { "days": ["mo"], "intervals": [] },
                { "days": ["th"], "season": { "from": "11-15", "until": "01-31" }, "intervals": [{ "from": "10:00", "until": "21:00" }] },
            ],
            "exceptions": [
                { "from": "2026-12-24", "until": "2026-12-26", "intervals": [], "note": "Closed over Christmas" },
                { "from": "2026-12-26", "until": "2026-12-26", "intervals": [{ "from": "12:00", "until": "16:00" }] },
            ],
        })
    }

    fn day(schedule: Value, date: &str, holidays: Value) -> Day {
        evaluate_json(schedule, date, date, holidays).unwrap().days.remove(0)
    }

    #[test]
    fn a_closed_place_has_no_hours() {
        let on_wednesday = |operating_status: Value| {
            let request =
                json!({ "schedule": museum(), "from": "2026-12-23", "until": "2026-12-23", "operatingStatus": operating_status });
            let day = evaluate(&serde_json::from_value(request).unwrap()).unwrap().days.remove(0);
            assert_eq!(day.date, "2026-12-23");
            (day.status, day.reason, day.intervals.len())
        };
        assert_eq!(on_wednesday(json!("operational")), (Status::Open, Reason::Weekly, 1));
        assert_eq!(on_wednesday(Value::Null), (Status::Open, Reason::Weekly, 1));
        assert_eq!(on_wednesday(json!("permanently_closed")), (Status::Closed, Reason::PermanentlyClosed, 0));
        assert_eq!(on_wednesday(json!("temporarily_closed")), (Status::Unknown, Reason::TemporarilyClosed, 0));
    }

    #[test]
    fn evaluates_week_season_and_exception() {
        let days = evaluate_json(museum(), "2026-12-21", "2026-12-27", json!([])).unwrap().days;
        let short: Vec<_> =
            days.iter().map(|d| (d.status, d.reason, d.intervals.first().map(|i| i.interval.until.as_str()))).collect();
        assert_eq!(
            short,
            [
                (Status::Closed, Reason::Weekly, None),
                (Status::Open, Reason::Weekly, Some("18:00")),
                (Status::Open, Reason::Weekly, Some("18:00")),
                (Status::Closed, Reason::Exception, None),
                (Status::Closed, Reason::Exception, None),
                (Status::Open, Reason::Exception, Some("16:00")),
                (Status::Open, Reason::Weekly, Some("18:00")),
            ]
        );
        assert_eq!(days[3].note.as_deref(), Some("Closed over Christmas"));
        assert_eq!(days[1].intervals[0].interval.last_admission.as_deref(), Some("17:15"));
        assert_eq!(day(museum(), "2026-12-17", json!([])).intervals[0].interval.until, "21:00");
        assert_eq!(day(museum(), "2026-10-15", json!([])).intervals[0].interval.until, "18:00");
    }

    #[test]
    fn what_nobody_said_is_unknown() {
        let weekdays = json!({ "weekly": [{ "days": ["mo"], "intervals": [{ "from": "09:00", "until": "17:00" }] }] });
        assert_eq!(day(weekdays, "2026-12-22", json!([])).status, Status::Unknown);
        assert_eq!(day(json!({}), "2026-12-22", json!([])).status, Status::Unknown);
        let mut dated = museum();
        dated["validUntil"] = json!("2026-12-31");
        let later = day(dated, "2027-01-05", json!([]));
        assert_eq!((later.status, later.reason), (Status::Unknown, Reason::OutsideValidity));
    }

    #[test]
    fn a_holiday_needs_a_statement() {
        let on_holiday = |rule: Value| {
            let mut schedule = museum();
            schedule["publicHolidays"] = rule;
            day(schedule, "2027-01-06", json!(["2027-01-06"])).status
        };
        assert_eq!(on_holiday(Value::Null), Status::Unknown);
        assert_eq!(on_holiday(json!("closed")), Status::Closed);
        assert_eq!(on_holiday(json!("regular")), Status::Open);
        assert!(!evaluate_json(museum(), "2027-01-06", "2027-01-06", Value::Null).unwrap().holidays_known);
    }

    #[test]
    fn on_a_special_day_the_normal_week_says_little() {
        let mut schedule = museum();
        let mut on = |date: &str, rule: Value| {
            schedule["publicHolidays"] = rule;
            let day = day(schedule.clone(), date, json!([]));
            (day.status, day.reason)
        };
        assert_eq!(on("2026-12-31", Value::Null), (Status::Unknown, Reason::SpecialDay));
        assert_eq!(on("2026-12-31", json!("closed")), (Status::Unknown, Reason::SpecialDay));
        assert_eq!(on("2026-12-31", json!("regular")), (Status::Open, Reason::Weekly));
        assert_eq!(on("2026-12-24", Value::Null), (Status::Closed, Reason::Exception));
    }

    #[test]
    fn a_rule_for_a_few_days_names_the_holidays_among_them() {
        let schedule = json!({ "weekly": [
            { "days": ALL, "intervals": [{ "from": "09:00", "until": "18:00" }] },
            { "days": ALL, "season": { "from": "11-01", "until": "03-31" }, "intervals": [{ "from": "10:00", "until": "16:00" }] },
            { "days": ALL, "season": { "from": "12-24", "until": "01-01" }, "intervals": [] },
        ] });
        let on = |date: &str| {
            let day = day(schedule.clone(), date, json!(["2026-12-08", "2026-12-25", "2027-01-01", "2027-05-01"]));
            (day.status, day.reason)
        };
        for date in ["2026-12-24", "2026-12-25", "2027-01-01"] {
            assert_eq!(on(date), (Status::Closed, Reason::Weekly), "{date}");
        }
        for date in ["2026-12-08", "2027-05-01"] {
            assert_eq!(on(date), (Status::Unknown, Reason::Holiday), "{date}");
        }
    }

    #[test]
    fn a_night_ends_on_the_next_day() {
        let bar = |until: &str, admission: Value| json!({ "weekly": [{ "days": ["fr"], "intervals": [{ "from": "20:00", "until": until, "lastAdmission": admission }] }] });
        let night = &day(bar("02:00", json!("01:30")), "2026-12-25", json!([])).intervals[0];
        assert!(night.until_next_day && night.last_admission_next_day);
        let evening = &day(bar("24:00", json!("23:00")), "2026-12-25", json!([])).intervals[0];
        assert!(!evening.until_next_day && !evening.last_admission_next_day);
    }

    /// The state at a moment and when it ends, with the holidays of December 2026 in Vienna.
    fn at_with(schedule: &Value, at: &str, operating_status: Value) -> (Status, Option<String>) {
        let calendar =
            json!({ "holidays": ["2026-12-08", "2026-12-25", "2026-12-26"], "specialDays": ["2026-12-24", "2026-12-31"] });
        let request = json!({ "schedule": schedule, "at": at, "calendar": calendar, "operatingStatus": operating_status });
        let opening = opening(&serde_json::from_value(request).unwrap()).unwrap();
        (opening.status, opening.changes_at)
    }

    fn at(schedule: &Value, at: &str) -> (Status, Option<String>) {
        at_with(schedule, at, Value::Null)
    }

    fn open(until: &str) -> (Status, Option<String>) {
        (Status::Open, Some(until.into()))
    }

    fn closed(until: &str) -> (Status, Option<String>) {
        (Status::Closed, Some(until.into()))
    }

    const OPEN: (Status, Option<String>) = (Status::Open, None);
    const CLOSED: (Status, Option<String>) = (Status::Closed, None);
    const UNKNOWN: (Status, Option<String>) = (Status::Unknown, None);

    fn daily(from: &str, until: &str) -> Value {
        json!({ "weekly": [{ "days": ALL, "intervals": [{ "from": from, "until": until }] }] })
    }

    #[test]
    fn a_place_is_open_from_the_first_minute_until_the_last() {
        // Tuesday, and closed on Mondays.
        for (time, expected) in [
            ("2026-12-15T09:59", closed("2026-12-15T10:00")),
            ("2026-12-15T10:00", open("2026-12-15T18:00")),
            ("2026-12-15T17:59", open("2026-12-15T18:00")),
            ("2026-12-15T18:00", closed("2026-12-16T10:00")),
            ("2026-12-13T20:00", closed("2026-12-15T10:00")),
        ] {
            assert_eq!(at(&museum(), time), expected, "{time}");
        }
        // The season of the museum has longer Thursdays.
        assert_eq!(at(&museum(), "2026-12-17T19:00"), open("2026-12-17T21:00"));
        assert_eq!(at(&museum(), "2026-10-15T19:00"), closed("2026-10-16T10:00"));
    }

    #[test]
    fn a_night_belongs_to_the_day_it_started_on() {
        let bar = json!({ "weekly": [
            { "days": ["fr", "sa"], "intervals": [{ "from": "20:00", "until": "02:00" }] },
            { "days": ["mo", "tu", "we", "th", "su"], "intervals": [] },
        ] });
        for (time, expected) in [
            ("2026-12-18T23:00", open("2026-12-19T02:00")),
            ("2026-12-19T01:59", open("2026-12-19T02:00")),
            ("2026-12-19T02:00", closed("2026-12-19T20:00")),
            ("2026-12-20T01:00", open("2026-12-20T02:00")),
            ("2026-12-18T01:00", closed("2026-12-18T20:00")),
        ] {
            assert_eq!(at(&bar, time), expected, "{time}");
        }
        // Also when the day after it is an exception.
        let mut before_party = bar;
        before_party["exceptions"] = json!([{ "from": "2026-12-19", "until": "2026-12-19", "intervals": [] }]);
        assert_eq!(at(&before_party, "2026-12-19T01:00"), open("2026-12-19T02:00"));
        assert_eq!(at(&before_party, "2026-12-19T21:00"), CLOSED);
    }

    #[test]
    fn intervals_that_touch_are_one() {
        let festival = json!({ "weekly": [
            { "days": ["fr"], "intervals": [{ "from": "10:00", "until": "14:00" }, { "from": "14:00", "until": "24:00" }] },
            { "days": ["sa"], "intervals": [{ "from": "00:00", "until": "05:00" }] },
            { "days": ["mo", "tu", "we", "th", "su"], "intervals": [] },
        ] });
        assert_eq!(at(&festival, "2026-12-18T11:00"), open("2026-12-19T05:00"));
        assert_eq!(at(&festival, "2026-12-19T00:00"), open("2026-12-19T05:00"));
        assert_eq!(at(&daily("18:00", "24:00"), "2026-12-15T19:00"), open("2026-12-16T00:00"));
    }

    #[test]
    fn nobody_can_say_what_comes_after_a_day_without_known_hours() {
        // From Christmas Eve to 26 December nobody said anything.
        let shop = daily("09:00", "18:00");
        assert_eq!(at(&shop, "2026-12-23T12:00"), open("2026-12-23T18:00"));
        assert_eq!(at(&shop, "2026-12-23T19:00"), CLOSED);
        for time in ["2026-12-24T00:00", "2026-12-25T12:00", "2026-12-26T23:59"] {
            assert_eq!(at(&shop, time), UNKNOWN, "{time}");
        }
        assert_eq!(at(&shop, "2026-12-27T08:00"), closed("2026-12-27T09:00"));
        assert_eq!(at(&json!({}), "2026-12-15T12:00"), UNKNOWN);

        let mut said = shop;
        said["publicHolidays"] = json!("closed");
        assert_eq!(at(&said, "2026-12-25T12:00"), closed("2026-12-27T09:00"));
        assert_eq!(at(&said, "2026-12-07T19:00"), closed("2026-12-09T09:00"));
    }

    #[test]
    fn the_night_of_a_day_without_known_hours_is_unknown_as_well() {
        let bar = daily("20:00", "02:00");
        assert_eq!(at(&bar, "2026-12-24T01:00"), open("2026-12-24T02:00"));
        assert_eq!(at(&bar, "2026-12-24T02:00"), UNKNOWN);
        assert_eq!(at(&bar, "2026-12-27T01:59"), UNKNOWN);
        assert_eq!(at(&bar, "2026-12-27T02:00"), closed("2026-12-27T20:00"));
        // It closes at midnight, whatever its hours on Christmas Eve are.
        assert_eq!(at(&daily("18:00", "24:00"), "2026-12-23T19:00"), open("2026-12-24T00:00"));
    }

    #[test]
    fn a_place_that_never_closes_has_no_end() {
        let station = |rule: Value| {
            let mut schedule = daily("00:00", "24:00");
            schedule["publicHolidays"] = rule;
            schedule
        };
        assert_eq!(at(&station(json!("regular")), "2026-12-23T12:00"), OPEN);
        assert_eq!(at(&station(json!("closed")), "2026-12-07T12:00"), open("2026-12-08T00:00"));
        // It may well stay open on Christmas Eve.
        assert_eq!(at(&station(Value::Null), "2026-12-23T12:00"), OPEN);
        assert_eq!(at(&daily("08:00", "08:00"), "2026-12-15T03:00"), OPEN);
    }

    #[test]
    fn a_closed_place_does_not_open() {
        let state = |operating_status: &str| at_with(&museum(), "2026-12-15T12:00", json!(operating_status));
        assert_eq!(state("operational"), open("2026-12-15T18:00"));
        assert_eq!(state("permanently_closed"), CLOSED);
        assert_eq!(state("temporarily_closed"), UNKNOWN);
        assert_eq!(at_with(&json!({}), "2026-12-15T12:00", json!("permanently_closed")), CLOSED);
    }

    #[test]
    fn looks_only_some_days_ahead() {
        let mut summer = daily("10:00", "18:00");
        summer["weekly"][0]["season"] = json!({ "from": "05-01", "until": "09-30" });
        summer["weekly"].as_array_mut().unwrap().push(json!({ "days": ALL, "intervals": [] }));
        assert_eq!(at(&summer, "2026-11-15T12:00"), CLOSED);
        assert_eq!(at(&summer, "2027-04-24T12:00"), closed("2027-05-01T10:00"));
        assert_eq!(at(&summer, "2027-04-23T12:00"), CLOSED);
    }

    #[test]
    fn refuses_a_moment_it_cannot_read() {
        for at in ["2026-12-15", "2026-12-15 12:00", "2026-12-15T24:00", "2026-12-15T12:00Z", "2026-02-30T12:00", "now"] {
            let request = json!({ "schedule": {}, "at": at });
            assert!(opening(&serde_json::from_value(request).unwrap()).is_err(), "{at}");
        }
    }

    #[test]
    fn refuses_what_it_cannot_read() {
        let weekly = |from: &str, until: &str, admission: Value| json!({ "weekly": [{ "days": ["mo"], "intervals": [{ "from": from, "until": until, "lastAdmission": admission }] }] });
        for schedule in [
            weekly("9:00", "18:00", Value::Null),
            weekly("09:00", "24:30", Value::Null),
            weekly("09:00", "18:00", json!("18:30")),
            weekly("09:00", "+8:00", Value::Null),
            json!({ "weekly": [{ "days": [], "intervals": [] }] }),
            json!({ "weekly": [{ "days": ["mo"], "intervals": [{ "from": "09:00", "until": "13:00" }, { "from": "12:00", "until": "18:00" }] }] }),
            json!({ "exceptions": [{ "from": "2027-02-30", "until": "2027-03-01", "intervals": [] }] }),
            json!({ "exceptions": [{ "from": "2027-03-02", "until": "2027-03-01", "intervals": [] }] }),
            json!({ "wekly": [] }),
        ] {
            assert!(evaluate_json(schedule.clone(), "2026-12-21", "2026-12-21", json!([])).is_err(), "{schedule}");
        }
        assert!(evaluate_json(json!({}), "2026-01-01", "2030-01-01", json!([])).is_err());
        assert!(evaluate_json(json!({}), "2026-01-02", "2026-01-01", json!([])).is_err());
    }

    #[test]
    fn the_calendar_is_right() {
        for (date, expected) in [("1970-01-01", 0), ("2000-02-29", 11_016), ("2026-12-22", 20_809)] {
            assert_eq!(parse_date(date).unwrap(), expected, "{date}");
        }
        assert_eq!(weekday(parse_date("2026-12-22").unwrap()), Weekday::Tu);
        assert!(parse_date("2027-02-29").is_err());
        for day in (-800_000..800_000).step_by(97) {
            let (y, m, d) = civil(day);
            assert_eq!(days_from_civil(y, i64::from(m), i64::from(d)), day);
        }
    }
}
