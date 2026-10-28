% NS_SELFTEST  Checks the MATLAB cavity solver against Ghia, Ghia & Shin (1982), Re = 100.
% Same reference data and acceptance threshold as NavierStokes.Cli/SelfTest.cs.

n = 41;
tic;
[u, v, p, info] = cavity(n, 100);
elapsed = toc;

% u along the vertical centreline x = L/2 (linear interpolation between columns)
dx = info.dx;
fi = 0.5 / dx;
i0 = min(floor(fi), n - 2);
w = fi - i0;
y = (0:n-1)' * dx;
uc = (1 - w) * u(:, i0 + 1) + w * u(:, i0 + 2);

ghiaY = [1.0000 0.9766 0.9688 0.9609 0.9531 0.8516 0.7344 0.6172 0.5000 ...
         0.4531 0.2813 0.1719 0.1016 0.0703 0.0625 0.0547 0.0000];
ghiaU = [1.00000 0.84123 0.78871 0.73722 0.68717 0.23151 0.00332 -0.13641 -0.20581 ...
         -0.21090 -0.15662 -0.10150 -0.06434 -0.04775 -0.04192 -0.03717 0.00000];

sim = interp1(y, uc, ghiaY);
rmse = sqrt(mean((sim - ghiaU).^2));

% divergence, skipping the rows next to the lid (corner singularity)
jj = 2:n-4;  ii = 2:n-1;
div = (u(jj, ii+1) - u(jj, ii-1)) / (2*dx) + (v(jj+1, ii) - v(jj-1, ii)) / (2*dx);
rmsDiv = sqrt(mean(div(:).^2));

fprintf('cavity %dx%d, Re %d: %d steps, t = %.2f, %.1f s\n', n, n, info.reynolds, info.steps, info.time, elapsed);
fprintf('  RMSE vs Ghia   : %.4f  (%s)\n', rmse, ifelse_(rmse < 0.03));
fprintf('  RMS divergence : %.2e  (%s)\n', rmsDiv, ifelse_(rmsDiv < 0.05));

function s = ifelse_(ok)
  if ok, s = 'OK'; else, s = 'FAILED'; end
end
