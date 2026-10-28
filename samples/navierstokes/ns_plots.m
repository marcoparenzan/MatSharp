% NS_PLOTS  Figures for the lid-driven cavity at Re = 100 (the MATLAB counterpart of NavierStokes.Core/Reports.cs):
%   figure 1  speed map with velocity arrows
%   figure 2  streamlines of the stream function psi = integral of u dy, as in CavitySolver.StreamFunction
%   figure 3  u(y) on the vertical centreline against Ghia, Ghia & Shin (1982)
%
%   matsharp --figures out run ns_plots.m

% n and maxSteps may be set by the caller (the test suite runs a small grid); the defaults reproduce the 41x41 run
if ~exist('n', 'var'), n = 41; end
if ~exist('maxSteps', 'var'), maxSteps = 40000; end
[u, v, p, info] = cavity(n, 100, maxSteps);
dx = info.dx;
x = (0:n-1) * dx;
[X, Y] = meshgrid(x, x);
speed = sqrt(u.^2 + v.^2);

% 1) speed + arrows (every second point so the arrows stay readable)
figure(1);
contourf(X, Y, speed, 14); colorbar; hold on
k = 1:2:n;
quiver(X(k, k), Y(k, k), u(k, k), v(k, k), 'k');
axis equal; axis([0 1 0 1]);
xlabel('x / L'); ylabel('y / L'); title(sprintf('Speed |u|/U, Re = %d', info.reynolds));

% 2) streamlines: psi(j) = psi(j-1) + (u(j) + u(j-1))/2 dy, so contours of psi are the flow lines
psi = zeros(n);
for j = 2:n
  psi(j, :) = psi(j-1, :) + 0.5 * (u(j, :) + u(j-1, :)) * dx;
end
figure(2);
contour(X, Y, psi, 18, 'k');
axis equal; axis([0 1 0 1]);
xlabel('x / L'); ylabel('y / L'); title('Streamlines');

% 3) centreline profile against the benchmark
ghiaY = [1.0000 0.9766 0.9688 0.9609 0.9531 0.8516 0.7344 0.6172 0.5000 ...
         0.4531 0.2813 0.1719 0.1016 0.0703 0.0625 0.0547 0.0000];
ghiaU = [1.00000 0.84123 0.78871 0.73722 0.68717 0.23151 0.00332 -0.13641 -0.20581 ...
         -0.21090 -0.15662 -0.10150 -0.06434 -0.04775 -0.04192 -0.03717 0.00000];
uc = u(:, (n + 1) / 2);
figure(3);
plot(uc, x, 'b', 'LineWidth', 1.5); hold on
plot(ghiaU, ghiaY, 'ro', 'MarkerSize', 6);
grid on
xlabel('u / U'); ylabel('y / L'); title('Vertical centreline, Re = 100');
legend(sprintf('MatSharp (%dx%d)', n, n), 'Ghia et al. 1982', 'Location', 'southeast');

