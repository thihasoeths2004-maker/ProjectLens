# Profile development

Implemented: current staff identity and workspace details, profile photo editing and enlargement, assigned projects, personal work summary, and password changes.

Current UI: liquid glass styling aligned with TaskDetails and HolidayList, with light/dark theme palettes, responsive layouts, keyboard focus states and reduced-motion support.

Profile identity and photo actions remain visible. Workspace details, work summary, projects and Account Security use accordions with compact previews. All panels start collapsed; one can be open at a time. Panels remain mounted to preserve filters, pagination and unsaved password fields while switching. Password validation feedback automatically opens Account Security.

Deferred improvements:
- Stage 7: sessions and sign-in history, including other-device session revocation.
- Preferences.
- Stage 3: editable staff details that require Staff entity changes.

Profile UI styling is isolated in `wwwroot/css/profile-liquid-glass.css` and the Profile components' scoped styles. Staff structure and password/security behavior are unchanged by this UI stage.
