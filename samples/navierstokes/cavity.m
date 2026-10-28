% CAVITY  Lid-driven cavity, 2-D incompressible Navier-Stokes.
%
%   [u, v, p, info] = cavity(n, reynolds, maxSteps, tol)
%
% Port of NavierStokes.Core/CavitySolver.cs: collocated n-by-n grid, finite
% differences, Chorin projection (Poisson for the pressure) and a hybrid
% convection scheme (centred when the cell Peclet number is < 2, upwind else).
% Dimensionless units: L = 1, U = 1, rho = 1, nu = 1/Re.
%
% The C# solver relaxes the pressure with in-place Gauss-Seidel SOR. That
% sweep is inherently sequential, so here it is red-black SOR instead:
% same fixed point, same over-relaxation (omega = 1.7), but each half-sweep is
% one vectorised statement.
%
% Arrays are indexed (row, col) = (y, x); row 1 is the bottom wall, row n the lid.

function [u, v, p, info] = cavity(n, reynolds, maxSteps, tol)
  if nargin < 1, n = 41; end
  if nargin < 2, reynolds = 100; end
  if nargin < 3, maxSteps = 40000; end
  if nargin < 4, tol = 1e-6; end

  L = 1; lid = 1; rho = 1;
  nu = lid * L / reynolds;
  dx = L / (n - 1);  dy = dx;
  dx2 = dx * dx;  dy2 = dy * dy;
  dt = min(0.2 * dx2 / nu, 0.2 * dx / lid);
  piters = 20;                      % pressure sweeps per step
  omega = 1.7;
  denom = 2 * (dx2 + dy2);

  u = zeros(n);  v = zeros(n);  p = zeros(n);
  u(n, :) = lid;

  % interior points split in two colours (linear, column-major indices)
  [J, I] = ndgrid(2:n-1, 2:n-1);
  lin = sub2ind([n n], J(:), I(:));
  colour = mod(J(:) + I(:), 2);
  sets = {lin(colour == 0), lin(colour == 1)};

  j = 2:n-1;  i = 2:n-1;
  steps = 0;  t = 0;
  energy = zeros(0, 2);

  for step = 1:maxSteps
    un = u;  vn = v;

    % 1) right-hand side of the pressure Poisson equation
    dudx = (un(j, i+1) - un(j, i-1)) / (2*dx);
    dvdy = (vn(j+1, i) - vn(j-1, i)) / (2*dy);
    dudy = (un(j+1, i) - un(j-1, i)) / (2*dy);
    dvdx = (vn(j, i+1) - vn(j, i-1)) / (2*dx);
    b = zeros(n);
    b(j, i) = rho * ((dudx + dvdy) / dt - dudx.^2 - 2 * dudy .* dvdx - dvdy.^2);

    % 2) pressure by red-black SOR
    for it = 1:piters
      for c = 1:2
        idx = sets{c};
        gs = ((p(idx+n) + p(idx-n)) * dy2 + (p(idx+1) + p(idx-1)) * dx2) / denom ...
             - dx2 * dy2 / denom * b(idx);
        p(idx) = p(idx) + omega * (gs - p(idx));
      end
      p(:, n) = p(:, n-1);  p(:, 1) = p(:, 2);
      p(1, :) = p(2, :);    p(n, :) = 0;
    end

    % 3) momentum: convection + pressure gradient + viscous diffusion
    u0 = un(j, i);  v0 = vn(j, i);
    lapU = (un(j, i+1) - 2*u0 + un(j, i-1)) / dx2 + (un(j+1, i) - 2*u0 + un(j-1, i)) / dy2;
    lapV = (vn(j, i+1) - 2*v0 + vn(j, i-1)) / dx2 + (vn(j+1, i) - 2*v0 + vn(j-1, i)) / dy2;
    convU = advect(un, u0, v0, j, i, dx, dy, nu);
    convV = advect(vn, u0, v0, j, i, dx, dy, nu);
    dpdx = (p(j, i+1) - p(j, i-1)) / (2*dx);
    dpdy = (p(j+1, i) - p(j-1, i)) / (2*dy);

    u(j, i) = u0 + dt * (-convU - dpdx / rho + nu * lapU);
    v(j, i) = v0 + dt * (-convV - dpdy / rho + nu * lapV);

    change = max(max(max(abs(u(j, i) - u0))), max(max(abs(v(j, i) - v0))));

    % velocity boundaries (the lid is applied last, so it wins at the corners)
    u(1, :) = 0;  v(1, :) = 0;
    u(:, 1) = 0;  v(:, 1) = 0;
    u(:, n) = 0;  v(:, n) = 0;
    u(n, :) = lid;  v(n, :) = 0;

    t = t + dt;  steps = step;
    if mod(step, 20) == 0
      energy(end+1, :) = [t, 0.5 * rho * sum(u(:).^2 + v(:).^2) * dx2];
    end
    if step > 100 && change / dt < tol, break; end
  end

  info = struct('n', n, 'reynolds', reynolds, 'steps', steps, 'time', t, ...
                'dt', dt, 'dx', dx, 'energy', energy);
end

% (u.grad) f with the hybrid scheme: centred if |u| dx / nu < 2, upwind otherwise
function c = advect(f, u, v, j, i, dx, dy, nu)
  fc = f(j, i);
  cenx = (f(j, i+1) - f(j, i-1)) / (2*dx);
  upx  = (u > 0) .* (fc - f(j, i-1)) / dx + (u <= 0) .* (f(j, i+1) - fc) / dx;
  ceny = (f(j+1, i) - f(j-1, i)) / (2*dy);
  upy  = (v > 0) .* (fc - f(j-1, i)) / dy + (v <= 0) .* (f(j+1, i) - fc) / dy;
  mx = abs(u) * dx / nu < 2;
  my = abs(v) * dy / nu < 2;
  ddx = mx .* cenx + ~mx .* upx;
  ddy = my .* ceny + ~my .* upy;
  c = u .* ddx + v .* ddy;
end
