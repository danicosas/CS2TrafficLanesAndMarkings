import { PathWrap } from "../mods/city-window.styles";

// A path, cut after each separator so that it can wrap (see PathWrap).
export const PathText = ({ path }: { path: string }) => (
  <PathWrap>
    {(path.match(/[^\\/]*[\\/]?/g) ?? []).filter((part) => part.length > 0).map((part, index) => (
      <span key={index}>{part}</span>
    ))}
  </PathWrap>
);
