import type { SettingsJoint } from "../../api/types";
import styles from "./JointLabel.module.css";

/** Names the Active joint budget in place of the owner switcher. */
export function JointLabel({ joint }: { joint: SettingsJoint | null }) {
  if (!joint) return null;
  return (
    <p className={styles.label}>{`Joint budget · with ${joint.partnerName}`}</p>
  );
}
