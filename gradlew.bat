@rem SpecterOS Gradle wrapper
@echo off
setlocal
set APP_HOME=%~dp0
set CLASSPATH=%APP_HOME%gradle\wrapper\gradle-wrapper.jar
set JAVA_EXE=java.exe
if not defined JAVA_HOME goto findJavaFromJavaHome
set JAVA_EXE=%JAVA_HOME%\bin\java.exe

:execute
"%JAVA_EXE%" -classpath "%CLASSPATH%" org.gradle.wrapper.GradleWrapperMain %*
exit /b %errorlevel%

:findJavaFromJavaHome
for /f "tokens=1,* delims=:" %%A in ("%JAVA_HOME%") do if not "%%A"=="" set JAVA_HOME=%%A
set JAVA_EXE=java.exe
:findJavaFromJavaHome
if defined JAVA_HOME goto execute
where java >nul 2>nul
if %errorlevel% neq 0 (
  echo Java not found. Install JDK 17 and set JAVA_HOME.
  exit /b 1
)
goto execute
