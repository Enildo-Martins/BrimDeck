# Weather

The weather page shows the weather of the current location or a saved city: the left column is the weather now and what needs attention, and the right column switches between the hourly forecast, the daily forecast and the details. The sources are Open-Meteo (nothing to set up) and [QWeather](#qweather) (with your own API host and API key).

## The weather page

**Left column: now**

- **Place**: an arrow before the name means the current location. A click opens the city menu with the current location and the saved cities, each with its last temperature; "Manage cities…" opens the weather settings.
- **Temperature and weather**: the temperature now, the weather, and today's range (such as "45–59°F"). Every temperature carries its unit (°C or °F).
- **Hints**, only what matters now:
  - Weather warnings, colored by level; several show as "and N more". A click shows the whole text in the right column, where you can page through them; a second click or Back returns.
  - One sentence: whether rain or snow comes within two hours and when it starts and stops; otherwise when precipitation comes within 24 hours, or when the sky clears or clouds over; then tonight's low, and the difference from yesterday when it is 3 degrees or more. QWeather's own words for the next two hours are used as they are.
  - The next two hours' precipitation, five minutes a bar, when there is any.
- **Four readings**: feels like, humidity, wind and air quality.
- **Update time and source**, with the update button at the right. After a failed update the line turns to the caution color and says "Update failed"; when the data is more than an hour old, the temperature and readings are dimmed, the sentence says how old the data is, and the hours that have passed are left out of the chart.

**Right column: Hourly, Daily, Details**, chosen with the switch at the top right; the choice is kept.

- **Hourly**: the temperature and the chance of precipitation in one chart, 24 hours at a time from three hours before the current one; the past is dimmed and a line marks now. The daytime is slightly lighter, with the sunset, the sunrise (each with its icon) and the next day marked below. The title names the day the chart starts on, with its date. Point at an hour to see its weather, temperature, chance of precipitation, wind, air quality and more. The arrows beside the title (12 hours a step; the chart slides there), the mouse wheel or a drag go back to midnight today, and on to 48 hours when the source gives a longer forecast; the panel opens at the default place again. Today's past hours come from Open-Meteo itself; QWeather gives none, so they come from the hours this PC recorded and, where it has none, from Open-Meteo. Hours with no data are not drawn.
- **Daily**: a row a day with the weather, the chance of precipitation (from 30%), the low and the high, and a bar whose place and length show the day's range among the listed days; today's bar has a dot at the temperature now. Point at a day to see its wind beside the title.
- **Details**: Now, Sun and moon, Air quality and Indices; readings and groups the source does not give are left out. Indices show their level; point at one for its advice.

**First use**: when the location could only be estimated from the network address, the hints say so and offer "Use precise location" (opens the Windows location settings) and "Choose a city". After either, the hint does not show again.

**Panel size**: under 600 wide the page has one column; under 220 high the left column keeps the place, the temperature and one line, and the hourly chart becomes eight cells, one every three hours. The page's size is set in Settings › Expanded view.

## When collapsed

Turn on "Current weather" for the notch or the capsule in Settings › Collapsed view › Content, and the island shows the weather icon and the temperature. Settings › Weather › When collapsed adds the place name (its last level) and the condition, and chooses the actual or the felt temperature. After two hours without a successful update the part is hidden rather than showing an old figure.

## Alerts

Alerts are [live notices](notices.md) that show once on the island, for the place the panel shows only:

- **Weather warnings**: when a new warning is issued for the place, its name in its level's color. The source must give warnings (QWeather).
- **Rain alerts**: once when rain or snow is to start within two hours, such as "Rain in 25 min"; once per spell. The source must give minute precipitation: QWeather (in China only, a value every 5 minutes) or Open-Meteo (a value every 15 minutes; outside central Europe and North America it is worked out from hourly data, so the alert may be less accurate).

Both can be turned off in Settings › Weather › Alerts. A rain alert soon goes out of date, so it shows on the island only and is not kept in the notice list; weather warnings are kept there.

### Updates in the background

While the weather page is not open, BrimDeck updates in the background only what is in use: the current conditions when the collapsed island shows the weather, warnings when weather warnings are on, and minute precipitation when rain alerts are on. With none of these, and the weather page not updated in the background, nothing is fetched and the location is not looked up. How often depends on Settings › General › Resource use:

| Resource use | Background updates | Location |
|---|---|---|
| Smooth | Every 10 minutes (QWeather) or 15 (Open-Meteo); with the weather page on, the hourly and daily forecasts, air quality and the rest are kept up to date too, so the page opens on current data | Every hour |
| Balanced | Every 15 minutes; the rest of the weather page is updated when the page opens | Every hour |
| Saver | Every 30 minutes; the rest of the weather page is updated when the page opens | Every 2 hours |

When the weather page opens, it shows the last data at once and updates meanwhile, replacing it in place when the update is done; the update button in the footer turns while it runs. Data more than an hour old is dimmed until an update succeeds.

## Settings

- **Location**: "Use current location", with the place found and how it was found below it; the saved cities, which can be dragged into order and removed (up to 10); "Add city" opens a search window: type a city, district, town or subdistrict, in part if you like. The first result is chosen at once; press Enter or click to add it, or move the choice with the arrow keys. A city lists its districts below it, and a district its towns and subdistricts.

**Services the search and the location use**: words in Chinese are looked up in Xiaomi Weather's place search (cities and districts, and places abroad) and China Weather's (towns and subdistricts); words in Latin letters in Open-Meteo's place names, or Xiaomi Weather's when Open-Meteo cannot be reached. The current location is named by Xiaomi Weather in China and by BigDataCloud elsewhere; without the Windows position, the network address is looked up at China Weather first and at ipwho.is when it is outside mainland China or that fails. These services receive only the words searched, the position or the network address; the weather itself still comes from Open-Meteo or QWeather.
- **Display**: the temperature unit (Celsius or Fahrenheit; with Fahrenheit, pressure is in inHg and distances in miles) and the wind speed unit (Beaufort scale, km/h, m/s or mph).
- **When collapsed** and **Alerts**: see above.
- **Data source**: "Automatic" uses QWeather once it is filled in, else Open-Meteo; either can also be chosen.

## Data sources

### Open-Meteo

Free, with no sign-up or setup. It gives the current conditions, hourly data (from midnight yesterday to 72 hours ahead), daily forecasts, air quality (US AQI) and minute precipitation, but no warnings or indices.

### QWeather

Needs your own API host and API key: sign up in the [QWeather console](https://console.qweather.com), create a project and a credential, then click "Fill in" under Settings › Weather › Data source › QWeather, where you can test the connection (it counts toward your usage). The key is stored encrypted on this PC. The free plan is enough for everyday use.

QWeather gives the current conditions, hourly and daily forecasts, air quality, minute precipitation (in China), warnings and indices; missing days of its daily forecast are filled from China Weather in China and from Open-Meteo elsewhere.

### Location

1. Windows location first (GPS or Wi-Fi, tens to hundreds of metres). With QWeather filled in, the coordinates are looked up to the district.
2. When Windows gives only a rough position, the place shows to the city only.
3. Without Windows location, the city is estimated from the network address.

### Updates and cache

While the weather page is open it updates every 15 minutes; after a failed update it tries again in 5 minutes, and at once when the network is back. Each kind of data is cached on its own and used while it is current, which saves requests; after a failed update the last data is still shown. The cache is kept on this PC, and entries unused for 14 days are removed.
