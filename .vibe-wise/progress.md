# Learning Progress

## Send screen design
- Learner reasoning: the view model needs the device list and the two lines; the preview is driven by the lines; check while typing to save the caregiver time; bad text stays with a red border (chosen after learning an Entry can't color one character); single target plus "All devices".
- Missed at first: chip/hold/beep state, and that the preview and counter are derived (computed) rather than stored. Explained by AI.

## Reusable controls
- Introduced: factory method vs ContentView control (factory = snapshot, can't be bound; control = live updates).
- Demonstrated: chose a control and limited it to Line1/Line2 (no stated reason).

## Data binding
- Introduced (2026-11-28): BindingContext, inheritance down the tree, CollectionView sets it per item, [ObservableProperty] change notification, BindableProperty as a binding target, x:Reference Source.
- Needs reinforcement: learner said "I don't even know what this binding stuff is" when quizzed; all three quiz answers were missing.

## Earlier history
- Steps 0–3 were done in tutor mode; see the Progress log in docs/tracks/app.md for the concepts covered.

## Protocol encoding (step 5)
- Introduced: unit tests / xUnit; a net10.0 test project can't reference the net10.0-android app; three project-layout options; throw vs. sanitize vs. result type.
- Learner first said "make an API" (mixed up web APIs with project structure) and "fail the unit test" (mixed up the test with runtime behavior); both were clarified.
- Learner decided: shared library Atlist.Core; throw exceptions so bugs are loud.
