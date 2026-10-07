# Profile development

Implemented: current staff identity and workspace details, profile photo editing and enlargement, assigned projects, personal work summary, and password changes.

Current UI: liquid glass styling aligned with TaskDetails and HolidayList, with light/dark theme palettes, responsive layouts, keyboard focus states and reduced-motion support.

Profile identity and photo actions remain visible. Workspace details, work summary, projects and Account Security use accordions with compact previews. All panels start collapsed; one can be open at a time. Panels remain mounted to preserve filters, pagination and unsaved password fields while switching. Password validation feedback automatically opens Account Security.

The photo editor uses a framed preview and a styled, keyboard-accessible file picker. Selected file details and unsaved changes are visible; Remove, Cancel and Save are grouped in the action bar. It stacks vertically in narrow spaces, and photo changes remain drafts until saved.

Account Security feedback appears once inside a liquid glass card, with a short title and next step. Its accordion subtitle stays neutral, and it does not create popup notifications. Temporary restrictions use amber; validation errors use red. Password-change success uses a short confirmation on the sign-in page. Password changes allow five attempts per staff member in a five-minute window; the retry message uses that same window setting.

Deferred improvements:
- Stage 7: sessions and sign-in history, including other-device session revocation.
- Preferences.
- Stage 3: editable staff details that require Staff entity changes.

Profile UI styling is isolated in `wwwroot/css/profile-liquid-glass.css` and the Profile components' scoped styles. Staff structure is unchanged. Password validation is unchanged; the attempt-limit window is five minutes.
