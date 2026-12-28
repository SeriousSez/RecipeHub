import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject, Injector } from '@angular/core';
import { tap } from 'rxjs';
import { ConfigService } from '../utils/config.service';
import { UserService } from './user.service';

// Resolve credentials on every request. Services can outlive a login.
export const sessionInterceptor: HttpInterceptorFn = (request, next) => {
  const api = new URL(inject(ConfigService).getApiURI());
  const url = new URL(request.url, document.baseURI);
  if (url.origin !== api.origin || url.pathname.startsWith('/auth/') || url.pathname === '/account/create') {
    return next(request);
  }

  const token = localStorage.getItem('authToken');
  if (!token) return next(request);
  const injector = inject(Injector);
  return next(request.clone({ setHeaders: { Authorization: 'Bearer ' + token } })).pipe(
    tap({ error: (error: HttpErrorResponse) => {
      // A late response from an earlier login must not sign out a new account.
      if (error.status === 401 && localStorage.getItem('authToken') === token) {
        injector.get(UserService).logout();
      }
    } })
  );
};
