import { Link } from 'react-router-dom';

export function Logo({ to = '/' }: { to?: string }) {
  return (
    <Link to={to} className="logo">
      <img src="/favicon.svg" alt="" width={28} height={28} />
      <span>QueueLess</span>
    </Link>
  );
}
