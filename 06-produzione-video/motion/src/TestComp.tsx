import { AbsoluteFill, interpolate, useCurrentFrame } from "remotion";

export type TestProps = { title: string };

export const TestComp: React.FC<TestProps> = ({ title }) => {
  const frame = useCurrentFrame();
  const opacity = interpolate(frame, [0, 20], [0, 1], { extrapolateRight: "clamp" });
  const y = interpolate(frame, [0, 30], [60, 0], { extrapolateRight: "clamp" });
  return (
    <AbsoluteFill style={{ backgroundColor: "#0b3d5c", justifyContent: "center", alignItems: "center" }}>
      <h1 style={{ color: "white", fontSize: 120, fontFamily: "Arial", opacity, transform: `translateY(${y}px)` }}>
        {title}
      </h1>
    </AbsoluteFill>
  );
};
