BBDown 1.6.3 扫码登录修复（crossDomain ticket -> Cookie）
==========================================================

问题：B站把扫码登录拆成了两步。poll 接口 code=0 时 data.url 里已经没有
SESSDATA，只有一个一次性、几分钟过期的 crossDomain ticket。原版 1.6.3 把这串
query 参数当成 Cookie 写进 BBDown.data，于是永远「你尚未登录B站账号」。

修复：在登录成功分支里判断 url 是否含 ticket；若是，则访问
  https://passport.biligame.com/x/passport-login/web/crossDomain?ticket=..&gourl=..
（手动跟随 302，逐个收集 Set-Cookie），拿到 SESSDATA 等后按原格式写回
BBDown.data（; 分隔，逗号转义为 %2C）。

文件：
  BBDown                         已编译的修补版（AOT，linux-x64，21MB）
  src/BBDownLoginUtil.cs         修补后的登录源码
  BBDown-login-crossdomain.patch 相对 1.6.3 tag 的 unified diff
  BBDown-1.6.3-src.tar.gz        官方 1.6.3 源码（master 已清空，只能用 tag 归档）
  build.sh                       一键重建

重建：./build.sh
安装：install -m755 out/BBDown /home/a/Bin/BBDown
原版备份：/home/a/Bin/BBDown.orig-1.6.3

验证：
  BBDown login                      # 扫码后日志应出现「正在用跨域 ticket 换取 Cookie」
  grep -c SESSDATA /home/a/Bin/BBDown.data
  BBDown -info <BV号>              # 不应再出现「你尚未登录B站账号」
