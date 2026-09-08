// One-shot: schedules a single animation frame and hands its timestamp back to the driver, which
// reschedules from inside the callback for as long as anything still wants frames. Keeping the loop
// on the .NET side is what lets it stop by simply not asking again.
export function requestFrame(driver) {
    requestAnimationFrame(stamp => driver.invokeMethodAsync('OnAnimationFrame', stamp));
}
