/** The R of the Ruentis logo (brand/logo) on a 64 px grid. */
const letter = (
  <>
    <path fillRule="evenodd" d="M12 10H34Q54 10 54 28 54 43 37 43H29L13 56V10ZM23 20H34Q43 20 43 28 43 35 34 35H23Z" />
    <path d="M31 38 53 55H39L23 42Z" />
  </>
);

/** The R beside the name. Takes the accent colour of the theme. Decorative; the name is text. */
export function BrandMark({ size = 32 }: { size?: number }) {
  return (
    <svg width={size} height={size} viewBox="8 6 50 54" aria-hidden="true" focusable="false" className="cx-mark" fill="currentColor">
      {letter}
    </svg>
  );
}

/** The app icon where there is no room for the name: the R in a speech bubble, drawn for dark backgrounds. Decorative. */
export function BrandIcon() {
  return (
    <svg width={40} height={40} viewBox="0 0 100 100" aria-hidden="true" focusable="false" className="cx-brand-icon">
      <path d="M29 7H70Q91 7 91 28V60Q91 75 78 81L81 93 62 82H29Q8 82 8 61V28Q8 7 29 7Z" fill="#204653" />
      <g fill="#36c8b3" transform="translate(11.72 4.72) scale(1.16)">{letter}</g>
    </svg>
  );
}
