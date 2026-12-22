// Runs the same script as on the command line, one stage at a time. A failed stage stops the build.
// The Jenkins computer needs: .NET 10 SDK, Docker, kind, kubectl.
// Add a "Secret text" credential with the ID jwt-key-4164 (at least 32 random characters).
pipeline {
    agent any
    options { disableConcurrentBuilds() }
    stages {
        stage('Test')         { steps { sh 'PIPELINE_LOG=jenkins-logs/1-test.log scripts/pipeline.sh test' } }
        stage('Build images') { steps { sh 'PIPELINE_LOG=jenkins-logs/2-build.log scripts/pipeline.sh build' } }
        stage('Load images')  { steps { sh 'PIPELINE_LOG=jenkins-logs/3-load.log scripts/pipeline.sh load' } }
        stage('Deploy') {
            steps {
                withCredentials([string(credentialsId: 'jwt-key-4164', variable: 'JWT_KEY')]) {
                    sh 'PIPELINE_LOG=jenkins-logs/4-deploy.log scripts/pipeline.sh deploy smoke'
                }
            }
        }
    }
    post { always { archiveArtifacts artifacts: 'jenkins-logs/*.log', allowEmptyArchive: true } }
}
