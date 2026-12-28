import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';

import { ConfigService } from '../../shared/utils/config.service';

import {BaseService} from '../../shared/services/base.service';

import { Observable } from 'rxjs';
import { map } from 'rxjs/operators';
import { User } from 'src/app/account/models/user.interface';

@Injectable()

export class DashboardService extends BaseService {

  baseUrl: string = '';

  constructor(private http: HttpClient, private configService: ConfigService) {
    super();
    this.baseUrl = configService.getApiURI();
  }

  getUsers(): Observable<User[]> {  
    return this.http.get<User[]>(this.baseUrl + "/dashboard/getusers")
      .pipe(map(details => {
        return details;
      }, (error: any) => console.log(error, "fails")
    ));
  }

  getRoles(): Observable<string[]> {
  return this.http.get<string[]>(this.baseUrl + "/dashboard/getRoles")
    .pipe(map(details => {
      return details;
    }, (error: any) => console.log(error, "fails")
  ));
  }

  addRole(user: User) {  
    return this.http.post<User>(this.baseUrl + "/dashboard/addRole", user)
      .pipe(map(details => {
        return details;
      }, (error: any) => console.log(error, "fails")
    ));
  }

  deleteUsers(users: User[]): Observable<User[]> {  
    return this.http.post<User[]>(this.baseUrl + "/dashboard/deleteUsers", users)
      .pipe(map(users => {
        return users;
      }, (error: any) => console.log(error, "fails")
    ));
  }
}