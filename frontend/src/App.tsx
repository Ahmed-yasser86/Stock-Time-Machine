import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import { Header } from './components/Header';
import { Footer } from './components/Footer';
import Landing from './pages/Landing';
import Methodology from './pages/Methodology';
import Investigate from './pages/Investigate';
import Snapshot from './pages/Snapshot';
// New screen: the 100-day moves investigation lives on its own route.
// No existing route or screen is altered by its presence.
import Moves from './pages/Moves';
import Compare from './pages/Compare';
// Hype route is additive (reason: Step 3 of hype-intelligence-plan): no
// existing route or screen is altered by its presence.
import Hype from './pages/Hype';
// Sector route is additive (reason: Issue 10 sector sweep): no existing
// route or screen is altered by its presence.
import Sector from './pages/Sector';
import { StageNav } from './components/StageNav';
import { AuthGate } from './components/AuthGate';

export default function App() {
  return (
    <BrowserRouter>
      <AuthGate>
      <div className="flex min-h-screen flex-col bg-bg text-fg">
        <Header />
        <a
          href="#main-content"
          className="sr-only focus:not-sr-only focus:absolute focus:left-4 focus:top-4 focus:z-50 focus:rounded focus:bg-surface focus:px-3 focus:py-2 focus:text-sm"
        >
          Skip to content
        </a>
        <main
          id="main-content"
          className="surface-grain mx-auto w-full max-w-6xl flex-1 px-4 py-8"
        >
          <StageNav />
          <Routes>
            <Route path="/" element={<Landing />} />
            <Route path="/methodology" element={<Methodology />} />
            <Route path="/investigate" element={<Investigate />} />
            <Route path="/snapshot" element={<Snapshot />} />
            <Route path="/moves" element={<Moves />} />
            <Route path="/compare" element={<Compare />} />
<Route path="/hype" element={<Hype />} />
<Route path="/sector" element={<Sector />} />
            {/* The legacy status dashboard is retired; the investigation is the product. */}
            <Route path="/dashboard" element={<Navigate to="/investigate" replace />} />
            <Route path="*" element={<Navigate to="/" replace />} />
          </Routes>
        </main>
        <Footer />
      </div>
      </AuthGate>
    </BrowserRouter>
  );
}
